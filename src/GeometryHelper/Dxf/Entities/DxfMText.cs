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
    /// An MTEXT of a DXF file, as AutoCAD's <c>MText</c>: words of several lines with their formatting, held at
    /// <see cref="Location"/> by its <see cref="Attachment"/>, <see cref="TextHeight"/> high, wrapping at <see cref="Width"/>,
    /// reading along <see cref="Direction"/> in the plane of its <see cref="Normal"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An MTEXT of <see cref="Contents"/> <c>{\fArial|b1;Bold}\PLine two</c> at (5, 5, 0), 2.5 high and 40 wide, turned by
    /// 30 degrees, reads as <see cref="Text"/> "Bold" and "Line two" on two lines, <see cref="Rotation"/> 0.5236 radians and
    /// <see cref="Direction"/> (0.866, 0.5, 0). Its location and direction are in world coordinates, as the file writes them.
    /// </para>
    /// <para>
    /// A property set writes its groups as <see cref="DxfWriter"/> writes a number, every other group of the record kept as
    /// it was; a property given the value it has changes nothing. A file of R12 has no MTEXT: one made in code, <c>new
    /// DxfMText { Contents = "B-12\\PM16", Location = new GeoPoint3(10, 20, 0) }</c>, is written there by
    /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> as one TEXT for each of its paragraphs, B-12 and M16, its
    /// formatting left out as <see cref="Text"/> leaves it out; the lines are not wrapped at its width, as AutoCAD's SAVEAS to
    /// R12 wraps them by the letters of the font, which the library does not read. The MTEXT itself stays in no file. <see cref="DxfEntity.GetGeometry"/> gives the <see cref="DxfText"/> <see cref="DxfReader"/> reads of it.
    /// </para>
    /// <para>
    /// Before R2018 an MTEXT's columns after its first are MTEXTs of their own, which it links to by handle in its extended
    /// data (<c>ACAD_MTEXT_COLUMNS</c>). It is one text to AutoCAD and ezdxf: moved by
    /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/> or its <see cref="Location"/>, <see cref="Rotation"/>,
    /// <see cref="Direction"/> or <see cref="Normal"/>, it moves them with it;
    /// given a <see cref="TextHeight"/> or <see cref="Height"/>, it gives them the same; erased, it takes them with it. Its
    /// <see cref="Contents"/> holds the words of its first column alone. A copy of it (<see cref="DxfEntity.Clone"/>,
    /// <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/>, an INSERT's <see cref="DxfBlockReference.Explode"/>) holds the
    /// words of them all itself, after a column break <c>\N</c> each for static columns, and links to none of them, so that no
    /// two MTEXTs claim the same columns: three static columns one, two and three come out as <c>one\Ntwo\Nthree</c>.
    /// </para>
    /// </remarks>
    public sealed partial class DxfMText : DxfEntity
    {
        // The groups of AcDbMText in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[]
            {
                100,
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
                90,
                63,
                421,
                431,
                45,
                441,
            }
        );

        private static readonly int[] Words = { 1, 3 };

        // The groups of the object an MTEXT of R2018 embeds for its columns (101 on), in the order ezdxf and AutoCAD write them.
        private static readonly int[] EmbeddedOrder =
        {
            101,
            70,
            10,
            20,
            30,
            11,
            21,
            31,
            40,
            41,
            42,
            43,
            71,
            72,
            44,
            45,
            73,
            74,
            46,
        };

        // The block of the extended data of ACAD a file older than R2018 keeps a text frame in.
        private const string TextBorders = "ACAD_MTEXT_TEXT_BORDERS";

        // Set while ChangeMask holds the mask of a drawing of R2000 in the groups of R2004.
        private bool _maskLifted;

        // Single spacing of the lines against the height of the letters, as AutoCAD spaces them.
        private const double SingleSpacing = 5.0 / 3.0;

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        // The record of a context of an annotative MTEXT, as AutoCAD 2021 writes it (check D35b).
        internal const string ContextType = "ACDB_MTEXTOBJECTCONTEXTDATA_CLASS";

        // The contexts of an annotative MTEXT and the groups of its shown one as last read, kept until the records of its file
        // next change (Shown).
        private Tuple<DxfItem, int, ShownContexts, ContextGroups> _contexts;

        /// <summary>
        /// Initializes an MTEXT with no words at the origin, 2.5 high, held at its top left, as AutoCAD's <c>new MText()</c>, on
        /// layer 0 in the text style Standard, in no file; give it its words and place before it is drawn.
        /// </summary>
        public DxfMText()
            : base(
                "MTEXT",
                new[]
                {
                    new DxfTypedValue(100, "AcDbMText"),
                    new DxfTypedValue(10, "0"),
                    new DxfTypedValue(20, "0"),
                    new DxfTypedValue(30, "0"),
                    new DxfTypedValue(40, "2.5"),
                    new DxfTypedValue(71, "1"),
                    new DxfTypedValue(1, string.Empty),
                }
            ) { }

        private DxfMText(DxfItem item)
            : base(item) { }

        /// <summary>An MTEXT made in code of its own groups, its marker AcDbMText first.</summary>
        private DxfMText(IEnumerable<DxfTypedValue> groups)
            : base("MTEXT", groups) { }

        /// <summary>
        /// Gets or sets the words of the MTEXT with their formatting (groups 3 and 1), as AutoCAD's <c>Contents</c>: as the file
        /// writes them, <c>\P</c> a new paragraph, <c>{\H1.5x;Big}</c> letters half as high again, but each escape of four
        /// digits read as the letter it stands for before the formatting, as AutoCAD 2021 reads it in a file of any version:
        /// <c>a\U+0110b</c> gives aĐb, <c>\U+D83D\U+DE00</c> the letter beyond U+FFFF of those two halves, <c>\U+0041</c> an A,
        /// <c>\\U+0110</c> a backslash and Đ, and <c>\U+005CP</c> the code of a new paragraph. <c>\U+0000</c> and an escape of
        /// fewer digits are kept as written. A caret and the character after it are read first, as AutoCAD reads them:
        /// <c>a^Jb</c> gives a, a line feed and b, <c>a^ b</c> gives a^b, and <c>a^@b</c> ends at a. Empty where the record
        /// gives none. Before R2018 an MTEXT whose later columns are MTEXTs of their own holds only the words of its first:
        /// those of the others are in their MTEXTs, as AutoCAD and ezdxf keep them.
        /// </summary>
        /// <value>Set, words with their formatting codes, with no line break: written in pieces of 250 characters, the last in
        /// group 1, a piece not ending between a caret and the character it goes with, nor between the two halves of a letter
        /// beyond U+FFFF, a caret written ^ and a space and a tab ^I, as AutoCAD writes them, so that <c>\S1^2;</c> is written
        /// <c>\S1^ 2;</c> and <c>m^2</c> reads back as m^2. In a file of R2007 or later every letter is written as it is but
        /// one beyond U+FFFF, written as the escapes of its two halves, as AutoCAD 2021 opens no DXF that holds its four bytes of UTF-8; in an older one a letter
        /// the file's code page lacks is written as its escape, as AutoCAD writes it. Each reads back as the letter. The words
        /// it has, as they are written or as they read, a line break read from an escape among them, change nothing.</value>
        /// <exception cref="ArgumentNullException">Thrown when the words set are null.</exception>
        /// <exception cref="ArgumentException">Thrown when the words set have a line break in them: a new paragraph is <c>\P</c>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public string Contents
        {
            get => DxfReader.Decode(DxfReader.Carets(Written));
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                // The words it has, as the file writes them or as they read, a line break read from an escape among them, change nothing.
                string written = Written;

                if (
                    string.Equals(DxfReader.InCaretForm(value), written, StringComparison.Ordinal)
                    || string.Equals(value, Contents, StringComparison.Ordinal)
                )
                {
                    return;
                }

                if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
                {
                    throw new ArgumentException(
                        "The words of an MTEXT have no line break in them: a new paragraph is written \\P.",
                        nameof(value)
                    );
                }

                SetWritten(DxfReader.InCaretForm(value));
            }
        }

        /// <summary>
        /// Sets the words of the MTEXT as the file writes them, carets and all, in pieces of 250 characters, the last in group
        /// 1, a piece not ending between a caret and the character it goes with, nor between the two halves of a letter beyond
        /// U+FFFF; the words it has written so change nothing.
        /// </summary>
        internal void SetWritten(string written)
        {
            if (string.Equals(written, Written, StringComparison.Ordinal))
            {
                return;
            }

            ReplaceGroups(0, Words, TextChunks(written).ToArray());
        }

        /// <summary>Splits written MTEXT words into 250-character groups (3 then 1), avoiding splitting a caret pair or surrogate pair.</summary>
        internal static List<KeyValuePair<int, string>> TextChunks(string written)
        {
            var groups = new List<KeyValuePair<int, string>>();
            int from = 0;

            while (written.Length - from > 250)
            {
                int piece = written[from + 249] == '^' || char.IsHighSurrogate(written[from + 249]) ? 249 : 250;
                groups.Add(new KeyValuePair<int, string>(3, written.Substring(from, piece)));
                from += piece;
            }

            groups.Add(new KeyValuePair<int, string>(1, written.Substring(from)));
            return groups;
        }

        /// <summary>The words of the MTEXT with their formatting as the file writes them (groups 3 and 1), escapes and all; empty where the record gives none.</summary>
        internal string Written
        {
            get
            {
                var text = new StringBuilder();
                string last = null;

                foreach (DxfTypedValue group in GetOwnGroups(0))
                {
                    if (group.TypeCode == 101)
                    {
                        break;
                    }

                    if (group.TypeCode == 3)
                    {
                        text.Append(group.Value);
                    }
                    else if (group.TypeCode == 1 && last == null)
                    {
                        last = group.Value;
                    }
                }

                return text.Append(last ?? string.Empty).ToString();
            }
        }

        /// <summary>
        /// Gets the words of the MTEXT without their formatting, as AutoCAD's <c>Text</c>: as <see cref="DxfReader"/> reads them,
        /// a new paragraph a line feed, a stack <c>\S1^2;</c> as 1/2, <c>%%d</c> a degree sign and an escape its letter; the
        /// words of its own column only, where its later columns are MTEXTs of their own, as <see cref="Contents"/> says.
        /// </summary>
        public string Text
        {
            get
            {
                if (Item.Shape is DxfText read)
                {
                    return read.Value;
                }

                // An MTEXT the reader leaves out, as one of no height, is read as one of height 1 at the origin would be.
                var record = new DxfReader.Record("MTEXT", 0);
                record.Add(10, "0");
                record.Add(20, "0");
                record.Add(40, "1");

                foreach (DxfTypedValue group in GetOwnGroups(0))
                {
                    if (group.TypeCode == 101)
                    {
                        break;
                    }

                    if (group.TypeCode == 3 || group.TypeCode == 1)
                    {
                        record.Add(group.TypeCode, group.Value);
                    }
                }

                foreach (object shape in DxfReader.ShapesOf(record, Tolerance.Default))
                {
                    if (shape is DxfText text)
                    {
                        return text.Value;
                    }
                }

                return string.Empty;
            }
        }

        /// <summary>
        /// Gets the words of the MTEXT with the codes of its fields in their places, as AutoCAD's <c>getMTextWithFieldCodes</c>:
        /// the code of its field (<see cref="DxfDBObject.GetField()"/>), its formatting codes with it, each field it holds standing
        /// as its code in its markers, at every depth. The MTEXT <c>{\H1.5x;Length} 2400 mm</c>, the length a field, gives
        /// <c>{\H1.5x;Length} %&lt;\AcObjProp Object(%&lt;\_ObjIdx 0&gt;%).Length \f "%lu2"&gt;% mm</c>, the object named by its index
        /// among the field's objects (331) as the file holds it; one with no field gives its <see cref="Contents"/>. Once the
        /// words are 1 000 000 characters long, the placeholders that follow are kept as written.
        /// </summary>
        /// <returns>The words with their formatting and the codes of their fields.</returns>
        public string GetMTextWithFieldCodes()
        {
            DxfField field = GetField();
            return field == null ? Contents : DxfField.WithCodes(field);
        }

        /// <summary>
        /// Makes the MTEXT's fields words, as AutoCAD's <c>ConvertFieldToText</c>: the field of its words taken out with its
        /// children, as <see cref="DxfDBObject.RemoveField()"/> takes it out, and its <see cref="Contents"/> (3 and 1) kept as they
        /// are, the values AutoCAD last gave the fields among them. Nothing where it has no field.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public void ConvertFieldToText() => RemoveField();

        /// <summary>
        /// Gets or sets where the MTEXT is held (groups 10, 20, 30), as AutoCAD's <c>Location</c>: in world coordinates, as the
        /// file writes it; the origin where the record gives none. An annotative MTEXT is held where its context of the scale
        /// 1:1 says (its 11, 21, 31), else its default context, as AutoCAD 2021 reads one whatever CANNOSCALE says, and as
        /// <see cref="DxfDBText.Position"/> reads a text: one whose record says (10, 40) and whose context of 1:1 says (14, 44)
        /// is held at (14, 44) (check D35b). Its <see cref="Direction"/>, <see cref="Rotation"/>, <see cref="Width"/>,
        /// <see cref="Height"/> and <see cref="Attachment"/> are that context's too, and its <see cref="TextHeight"/> that of
        /// its scale.
        /// </summary>
        /// <value>Set, the point; an annotative one's written into the context it is read at, and into its record where that
        /// context is the default, whose data the record holds, as AutoCAD 2021 writes it. So for each of those properties.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public GeoPoint3 Location
        {
            get
            {
                GeoPoint3 own = Point(10, Origin);
                return
                    Shown(out ContextGroups shown) != null && shown.Has(MTextContext.AtX) && shown.Has(MTextContext.AtY)
                    ? new GeoPoint3(
                        shown.Value(MTextContext.AtX, 0.0),
                        shown.Value(MTextContext.AtY, 0.0),
                        shown.Value(MTextContext.AtZ, own.Z)
                    )
                    : own;
            }
            set
            {
                ShownContexts contexts = Shown(out ContextGroups shown);

                if (contexts == null)
                {
                    Carried(() => SetAt(10, value, Origin));
                    return;
                }

                if (!value.IsValid)
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                GeoPoint3 now = Location;

                if (Same(value.X, now.X) && Same(value.Y, now.Y) && Same(value.Z, now.Z))
                {
                    return;
                }

                Carried(() =>
                {
                    if (contexts.ShownIsDefault)
                    {
                        SetAt(10, value, Origin);
                    }

                    shown.Write(MTextContext.AtX, value.X, MTextContext.AtY, value.Y);
                    shown.Write(MTextContext.AtZ, value.Z);
                });
            }
        }

        /// <summary>
        /// Gets or sets how high the letters are (group 40), as AutoCAD's <c>TextHeight</c>; 2.5 where the record gives none. An
        /// annotative MTEXT's is as high as the scale it is read at makes it (<see cref="Location"/>): its record holds the
        /// height at its default scale, so that one 2.5 high at the default 1:2 is 1.25 high at 1:1, as AutoCAD 2021 reads it.
        /// </summary>
        /// <value>Set, the height; an annotative one's record given the height at its default scale, 10 for 5 at 1:1 where 1:2
        /// is the default, as AutoCAD 2021 writes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public double TextHeight
        {
            get
            {
                ShownContexts contexts = Shown(out _);
                return contexts == null ? Number(40, 2.5) : Number(40, 2.5) * contexts.HeightFactor;
            }
            set
            {
                if (!Same(value, TextHeight))
                {
                    Guard.Positive(
                        value,
                        nameof(value),
                        "The height of a text has to be a finite number above nought."
                    );
                    List<DxfMText> columns = ColumnTexts();
                    ShownContexts contexts = Shown(out _);
                    SetNumber(40, contexts == null ? value : value / contexts.HeightFactor, 2.5);

                    foreach (DxfMText column in columns)
                    {
                        column.TextHeight = value;
                    }
                }
            }
        }

        /// <summary>
        /// Gets or sets the width the lines wrap at (group 41), as AutoCAD's <c>Width</c>; nought, no wrapping, where the record
        /// gives none. An MTEXT in columns before R2018 (AC1032), whose 41 holds the width of a column, is as wide as all its
        /// columns with the gutters between them, as AutoCAD 2021 reads it: two static columns 50 wide with a gutter of 10 in
        /// R2007 or R2000 make an MTEXT 110 wide, thirteen dynamic ones 770, and one 50, though AutoCAD writes 41 50 on each.
        /// An annotative MTEXT is as wide as the context it is read at says (its 40), at that scale, not as its record says
        /// (<see cref="Location"/>): AutoCAD 2021 read one whose record says 40 and whose context of 1:1 says 30 as 30 wide,
        /// whatever its default (check D35b).
        /// </summary>
        /// <value>
        /// Set, written as group 41. On an R2018 MTEXT in dynamic columns of auto height, setting <see cref="Width"/> also
        /// recounts <see cref="ColumnCount"/> from the total width, column width and gutter, keeping groups 40, 42 and 72 of
        /// its embedded object in step. An MTEXT in columns before R2018 is left as it is, its 41 and its columns, as AutoCAD
        /// 2021 saves one: its 8D of two static columns 50 wide with a gutter of 10, of R2000 and of R2007, given the width
        /// 80, read 80 until it was saved, and was saved with 41 50 and its columns as they were, 110 wide when opened again
        /// (its 09-h); the library, whose drawing is its file, reads it 110 wide straight away. Its columns are given their
        /// widths by <see cref="ColumnWidth"/>, <see cref="ColumnGutterWidth"/> and <see cref="ColumnCount"/>.
        /// </value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the width set is below nought or not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public double Width
        {
            get
            {
                ColumnSet columns = SpanningColumns();
                return columns != null ? Span(columns, true) : ShownWidth();
            }
            set
            {
                ColumnSet columns = SpanningColumns();

                if (Same(value, columns != null ? Span(columns, true) : ShownWidth()))
                {
                    return;
                }

                if (columns == null)
                {
                    // An annotative one's width is its context's own, at its scale, not the record's scaled (check D35b).
                    ShownContexts contexts = Shown(out ContextGroups shown);

                    if (contexts == null || contexts.ShownIsDefault || !shown.Has(MTextContext.Wide))
                    {
                        WrapWidth = value;
                        ColumnSet embedded = Columns();

                        if (
                            (embedded.Embedded || embedded.InContext)
                            && embedded.Type == DxfColumnType.DynamicColumns
                            && embedded.Auto
                            && embedded.Width > 0.0
                        )
                        {
                            double each = embedded.Width + embedded.Gutter;

                            if (value > 0.0 && each > 1E-6)
                            {
                                embedded.Count = Math.Max(
                                    1,
                                    (int)Math.Round((value + embedded.Gutter) / each, MidpointRounding.ToEven)
                                );
                            }

                            WriteColumns(embedded, true);
                        }
                    }
                    else
                    {
                        Guard.NonNegative(
                            value,
                            nameof(value),
                            "The width of an MTEXT has to be a finite number of nought or more."
                        );
                    }

                    shown?.Write(MTextContext.Wide, value);
                    return;
                }

                Guard.NonNegative(
                    value,
                    nameof(value),
                    "The width of an MTEXT has to be a finite number of nought or more."
                );

                if (IsErased)
                {
                    throw new InvalidOperationException(
                        "The MTEXT " + (Handle ?? string.Empty) + " is erased, and is not changed."
                    );
                }
            }
        }

        /// <summary>The columns of an MTEXT before R2018 its extended data holds, whose span is its width; null for any other MTEXT.</summary>
        private ColumnSet SpanningColumns()
        {
            ColumnSet columns = Item.File.Supports(1032) ? null : Columns();
            return columns != null && columns.InXData && columns.Type != DxfColumnType.NoColumns ? columns : null;
        }

        /// <summary>The width the lines wrap at as the MTEXT is read: that of the context it is shown at (40) where it holds one, else <see cref="WrapWidth"/>.</summary>
        private double ShownWidth() =>
            Shown(out ContextGroups shown) != null && shown.Has(MTextContext.Wide)
                ? shown.Value(MTextContext.Wide, 0.0)
                : WrapWidth;

        /// <summary>The width of group 41 as the record gives it, nought where it gives none; set, written there.</summary>
        private double WrapWidth
        {
            get => Number(41, 0.0);
            set
            {
                if (!Same(value, WrapWidth))
                {
                    Guard.NonNegative(
                        value,
                        nameof(value),
                        "The width of an MTEXT has to be a finite number of nought or more."
                    );
                    SetNumber(41, value, 0.0);
                }
            }
        }

        /// <summary>
        /// Gets or sets the height of the box the MTEXT is given (group 46), as AutoCAD's <c>Height</c>; where the record gives
        /// none, the height of its columns of one height, from its embedded object (41) or its extended data of ACAD
        /// (<c>ACAD_MTEXT_DEFINED_HEIGHT</c>), as ezdxf reads it; nought where it gives neither, and from R2007 for dynamic
        /// columns of their own heights, whose <c>ACAD_MTEXT_DEFINED_HEIGHT</c> is the first column's, as AutoCAD 2021 writes and
        /// reads it. A file older than R2007 (AC1021) has no group 46, and its height is that of the extended data whatever the
        /// columns: the MTEXT of R2000 in three static columns 30 high has the height 30, and AutoCAD 2021 read its own R2000
        /// MTEXT in dynamic columns 15, 25 and 0 high, of the defined height 15, as 15 high (its 09-a). An annotative MTEXT's is
        /// that of the context it is read at (its 41), as its <see cref="Width"/> is.
        /// </summary>
        /// <value>Set, written as group 46 from R2007; before it in <c>ACAD_MTEXT_DEFINED_HEIGHT</c>, set there only on an MTEXT in
        /// columns of one height, as the first column's height is that of dynamic columns of their own heights.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is below nought or not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or a height is set in a file older than
        /// R2007 on an MTEXT that is not in columns of one height.</exception>
        public double Height
        {
            get =>
                Shown(out ContextGroups shown) != null && shown.Has(MTextContext.High)
                    ? shown.Value(MTextContext.High, 0.0)
                    : OwnHeight;
            set
            {
                if (!Same(value, Height))
                {
                    Guard.NonNegative(
                        value,
                        nameof(value),
                        "The height of an MTEXT's box has to be a finite number of nought or more."
                    );

                    // An annotative one's box is its context's own, as its width is (check D35b).
                    ShownContexts contexts = Shown(out ContextGroups shown);

                    if (contexts != null && shown.Has(MTextContext.High))
                    {
                        shown.Write(MTextContext.High, value);

                        if (!contexts.ShownIsDefault)
                        {
                            return;
                        }
                    }

                    if (!Item.File.Supports(1021))
                    {
                        ColumnSet columns = Columns();

                        if (
                            !columns.InXData
                            || columns.Type == DxfColumnType.NoColumns
                            || (columns.Type == DxfColumnType.DynamicColumns && !columns.Auto)
                        )
                        {
                            throw new InvalidOperationException(
                                "A DXF older than R2007 (AC1021) has no height of an MTEXT's box but in the extended data of its columns."
                            );
                        }

                        columns.Defined = value;
                        WriteColumns(columns, false);
                        HeightToColumns();
                        return;
                    }

                    Set(new KeyValuePair<int, string>(46, Numbers.Exact(value + 0.0)));
                    HeightToColumns();
                }
            }
        }

        /// <summary>The height of the MTEXT's box as its record gives it, as <see cref="Height"/> reads one of no contexts.</summary>
        private double OwnHeight =>
            Value(46) != null ? Number(46, 0.0)
            : !Item.File.Supports(1021) ? RecordColumns().Defined ?? 0.0
            : OneHeight(RecordColumns());

        /// <summary>
        /// Gets the width the MTEXT's words take, as AutoCAD's <c>ActualWidth</c>: where the drawing's
        /// <see cref="DxfDatabase.FontSearchPath"/> finds the SHX or TrueType font of its style, the width of its widest line,
        /// laid out as AutoCAD 2021 lays them out (checks F1a, F2 and F4): a line from its first ink, or its start where it
        /// starts with a space, to the ink of its last letter that is no space, the spaces after it left out, a line of spaces
        /// alone as wide as they move the pen: "ABC" of txt.shx 4 high is 10.667 wide, and "   ABC" 22.667; of a TrueType font,
        /// ink left of the line's start not counted, "A" of arial.ttf 4 high 3.735 wide, from 0. The lines are its paragraphs
        /// (<c>\P</c>), wrapped at its <see cref="Width"/> where it has one: "The quick brown fox jumps over the lazy dog and keeps
        /// on running" of txt.shx 4 high, 41 wide, is seven lines, the widest 38. Elsewhere, group 42 as the file writes it;
        /// nought where it gives none.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A line breaks after the spaces between words and before or after a letter of Chinese, Japanese or Korean writing, but
        /// not before a sign a line does not begin with, as a comma or a closing bracket, nor after an opening one; a word moves
        /// down where the line would reach the width, measured from the start of the line to where the pen stands at that word
        /// and the word's own ink (romans.shx "H H t" 4 high fits a width of 17.91, not of 17.9, though inked 17.524 wide); a
        /// word longer than the width stays whole on a line of its own, wider than the width.
        /// </para>
        /// <para>
        /// The words measured are of plain letters, %%c, %%d and %%p, <c>\~</c>, and the codes of the width, height and spread
        /// of the letters, <c>\W0.7;</c>, <c>\H8;</c>, <c>\H2x;</c> and <c>\T1.5;</c>, which take the letters after them to that
        /// width, height and spread, in braces or not, a TrueType font's letters after such a change set on from the ink of
        /// those before it (checks F2 and F4) and spread not at all; stacks (<c>\S</c>) of a TrueType font: arial "{\H4;big}" 2 high is 6.718 by
        /// 5.176 and "\S1/2;" 1.325 by 4.683; the codes that hold letters in a line (<c>\A</c>), line them under, over or
        /// through (<c>\L</c>, <c>\O</c>, <c>\K</c>) and colour them (<c>\C</c>, <c>\c</c>); a style as wide as high and upright;
        /// letters its font has; no columns, or dynamic ones of a count of one, which AutoCAD 2021 writes for an MTEXT it has
        /// wrapped; a line feed (<c>^J</c>) among the words is a new paragraph. Slanted letters (<c>\Q</c>), other fonts
        /// (<c>\f</c>), indents and tabs (<c>\p</c>) are not measured, nor of a TrueType font a group of braces that changes the
        /// height and holds no letter, or a stack with nothing above its line, and no stack of an SHX font.
        /// </para>
        /// </remarks>
        public double ActualWidth
        {
            get
            {
                (Columned? columned, DxfMTextLayout layout) = Measured();
                return columned?.Width ?? layout?.ActualWidth ?? Unmeasured(42);
            }
        }

        /// <summary>
        /// Gets the height the MTEXT's words take, as AutoCAD's <c>ActualHeight</c>: where <see cref="ActualWidth"/> measures
        /// them, from the top of the first line to the foot of the last, as AutoCAD 2021 lays them out (checks F1a and F4): a
        /// line of one height from the lower of its baseline and the bottom of its ink up to the higher of the height of its
        /// letters and the top of its ink, a line drawn under them a fifth of their height below the baseline and over them a
        /// fifth above their height: "ABC" of txt.shx 4 high is 4 high, and "g" 5.333. With its line spacing at least (group 73
        /// of 1), the top of each line is the factor (44) times the top of the line before, a third of that line's height and a
        /// third of the MTEXT's <see cref="TextHeight"/> below the top of the line before it, so that "ABC\PDE" 4 high is 10.667
        /// high and "ABC\P{\H3x;ABC}\PDEF" 28; spaced exactly (2), the MTEXT is its height, the spacing of each line after the
        /// first and a third of its height high, whatever its letters: "ABC\PDE" 12. An empty paragraph at the end is no line:
        /// "ABC\P" is 4 high, "ABC\P\P" 10.667. Elsewhere, group 43 as the file writes it; nought where it gives none.
        /// </summary>
        public double ActualHeight
        {
            get
            {
                (Columned? columned, DxfMTextLayout layout) = Measured();
                return columned?.Height ?? layout?.ActualHeight ?? Unmeasured(43);
            }
        }

        /// <summary>The width of the MTEXT's words where the drawing's fonts measure them as one line, shorter than the <see cref="Width"/> where it has one, as <see cref="ActualWidth"/> says; null where they do not.</summary>
        internal double? MeasuredWidth
        {
            get
            {
                DxfMTextLayout layout = Layout();
                double wrap = Width;
                return layout == null || layout.Lines.Count != 1 || (wrap > 0.0 && !(layout.ActualWidth < wrap))
                    ? (double?)null
                    : layout.ActualWidth;
            }
        }

        /// <summary>
        /// Gets the box the MTEXT fills, as AutoCAD's <c>GeometricExtents</c>: where <see cref="ActualWidth"/> measures its words,
        /// the box AutoCAD 2021 gives it (check F4), as wide as its <see cref="Width"/>, or its <see cref="ActualWidth"/> where it
        /// has none, and <see cref="ActualHeight"/> high, held at its <see cref="Location"/> by its <see cref="Attachment"/>,
        /// along its <see cref="Direction"/> in the plane of its <see cref="Normal"/>: "ABC\PDE" of txt.shx 4 high, 41 wide, held
        /// at its top left at (10, 20, 0), from (10, 9.333, 0) to (51, 20, 0). Elsewhere as
        /// <see cref="DxfEntity.GeometricExtents"/> gives it.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown, with no font, as <see cref="DxfEntity.GeometricExtents"/> throws.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                (Columned? columned, DxfMTextLayout layout) = Measured();

                if (columned == null && layout == null)
                {
                    return base.GeometricExtents;
                }

                int attachment = (int)Attachment;
                attachment = attachment >= 1 && attachment <= 9 ? attachment - 1 : 0;
                double wide = columned?.Width ?? (Width > 0.0 ? Width : layout.ActualWidth);
                double high = columned?.Height ?? layout.ActualHeight;
                double left = -(attachment % 3) * wide / 2.0;
                // Columns are held by the highest of them, as AutoCAD 2021's extents show, whatever height they are given.
                double top = (attachment / 3) * high / 2.0;
                GeoTransform3 frame = Frame();
                double minX = double.PositiveInfinity,
                    minY = double.PositiveInfinity,
                    minZ = double.PositiveInfinity;
                double maxX = double.NegativeInfinity,
                    maxY = double.NegativeInfinity,
                    maxZ = double.NegativeInfinity;

                foreach (double x in new[] { left, left + wide })
                {
                    foreach (double y in new[] { top - high, top })
                    {
                        GeoPoint3 corner = frame.Transform(new GeoPoint3(x, y, 0.0));
                        minX = Math.Min(minX, corner.X);
                        minY = Math.Min(minY, corner.Y);
                        minZ = Math.Min(minZ, corner.Z);
                        maxX = Math.Max(maxX, corner.X);
                        maxY = Math.Max(maxY, corner.Y);
                        maxZ = Math.Max(maxZ, corner.Z);
                    }
                }

                return new GeoAabb3(new GeoPoint3(minX, minY, minZ), new GeoPoint3(maxX, maxY, maxZ));
            }
        }

        /// <summary>
        /// The drawing whose fonts and text style lay out the words of an MTEXT made in no drawing, as a multileader's are when it
        /// is exploded; null for every other, which is laid out in the drawing it is in or was copied from.
        /// </summary>
        internal DxfDatabase MeasuredIn { get; set; }

        /// <summary>
        /// Whether a change of slant (<c>\Q</c>) is laid out, a TEXT of each run, as the saving of an attribute of several lines
        /// to an older version wants; else the words are not measured, AutoCAD 2021 setting the words after it on otherwise.
        /// </summary>
        internal bool LaySlants { get; set; }

        // The width and the height of words in columns.
        private struct Columned
        {
            internal double Width;
            internal double Height;
        }

        // The words measured, folded into columns or laid out as one; the columns of the MTEXT read once.
        private (Columned? Columns, DxfMTextLayout Layout) Measured()
        {
            ColumnSet columns = Columns();
            bool none = columns.Type == DxfColumnType.NoColumns;

            if (!none && InColumns(columns) is Columned folded)
            {
                return (folded, null);
            }

            bool one = none || (columns.Type == DxfColumnType.DynamicColumns && ColumnCount <= 1);
            return (null, one ? Layout(stacks: true, checkedColumns: true, changes: true) : null);
        }

        /// <summary>
        /// The width and the height of words in columns as AutoCAD 2021 measures them: laid out at a column's width and folded
        /// into the columns (<see cref="DxfMTextLayout.Fold"/>); as wide as the columns of static ones counted, or those the
        /// words fill of dynamic ones, their gutters between them, as wide as the words where that is one; as high as the
        /// highest. Null for an MTEXT not measured, or of dynamic columns the words fill one of.
        /// </summary>
        private Columned? InColumns(ColumnSet columns)
        {
            bool fixedCount = columns.Type == DxfColumnType.StaticColumns;
            bool manual = columns.Type == DxfColumnType.DynamicColumns && !columns.Auto;
            double defined = Height;

            if (
                !(columns.Width > 0.0)
                || !TryColumnFont(out DxfFont font, out DxfFonts.Big big)
                // Dynamic columns of one height and none are not measured.
                || (!fixedCount && !manual && !(defined > 0.0))
            )
            {
                return null;
            }

            DxfMTextLayout layout = DxfMTextLayout.Of(
                font,
                big,
                Written,
                TextHeight,
                columns.Width,
                LineSpacingFactor,
                LineSpacingStyle == DxfLineSpacingStyle.Exactly,
                columns: true,
                fonts: LayingFonts()
            );

            if (layout == null)
            {
                return null;
            }

            layout.Fold(
                // A column of their own heights given none, and each after those given, takes all the words left.
                column =>
                    !manual ? defined
                    : column < columns.Heights.Count && columns.Heights[column] > 0.0 ? columns.Heights[column]
                    : double.PositiveInfinity,
                fixedCount ? Math.Max(columns.Count, 1) : 0,
                out int filled,
                out double highest
            );

            if (!fixedCount && filled < 2 && columns.Count < 2)
            {
                return null;
            }

            int across = fixedCount ? columns.Count : filled;
            return new Columned
            {
                Width = across > 1 ? (across * columns.Width) + ((across - 1) * columns.Gutter) : layout.ActualWidth,
                Height = highest,
            };
        }

        // Where the words are not measured, what the file says: groups 42 and 43, and of columns those of the embedded object.
        private double Unmeasured(int code)
        {
            double given = Number(code, 0.0);

            if (given == 0.0 && ColumnType != DxfColumnType.NoColumns)
            {
                foreach (DxfTypedValue group in EmbeddedGroups())
                {
                    if (group.TypeCode == code)
                    {
                        return Real(group.Value);
                    }
                }
            }

            return given;
        }

        /// <summary>Whether the words flow in one column: an MTEXT with no columns, or dynamic columns of a count of one, which AutoCAD 2021 writes for the MTEXT of a box it has wrapped.</summary>
        private bool OneColumn() =>
            ColumnType == DxfColumnType.NoColumns || (ColumnType == DxfColumnType.DynamicColumns && ColumnCount <= 1);

        /// <summary>
        /// The width and the height of the words as the drawing's fonts lay them out, stacks as AutoCAD stacks them; false where
        /// they do not. As the words of a table's <paramref name="cell"/> they are measured further, at the style's width factor
        /// and oblique angle (see <see cref="DxfFonts.MTextLetters"/>).
        /// </summary>
        internal bool TryLaidSize(out double width, out double height, bool cell = false)
        {
            DxfMTextLayout layout = Layout(true, false, cell);
            width = layout?.ActualWidth ?? 0.0;
            height = layout?.ActualHeight ?? 0.0;
            return layout != null;
        }

        /// <summary>The MTEXT's words laid out in lines, as <see cref="ActualWidth"/> measures them; null where they are not.</summary>
        private DxfMTextLayout Layout(
            bool stacks = false,
            bool strikes = false,
            bool cell = false,
            bool checkedColumns = false,
            bool changes = false
        )
        {
            if (!TryColumnFont(out DxfFont font, out DxfFonts.Big big, cell) || (!checkedColumns && !OneColumn()))
            {
                return null;
            }

            return DxfMTextLayout.Of(
                font,
                big,
                Written,
                TextHeight,
                Width,
                LineSpacingFactor,
                LineSpacingStyle == DxfLineSpacingStyle.Exactly,
                stacks,
                strikes,
                cell
                    ? new DxfFonts.CellWords(
                        LayingFonts(),
                        LayingStyle().XScale,
                        Math.Tan(LayingStyle().ObliquingAngle)
                    )
                    : null,
                fonts: LayingFonts(),
                slants: LaySlants,
                changes: changes
            );
        }

        // A copy in no drawing is laid out in the fonts of the drawing it was copied from, as a table's words are when it is exploded.
        private DxfFonts LayingFonts() =>
            MeasuredIn?.Fonts ?? (IsResident ? Item.File : Item.File.Origin)?.Database?.Fonts;

        /// <summary>The text style the words are laid out in; null where the drawing has none of their name.</summary>
        internal DxfTextStyleTableRecord LayingStyle()
        {
            DxfTextStyleTableRecord style = TextStyle;

            if (style == null && MeasuredIn != null && MeasuredIn.TextStyleTable.Has(TextStyleName))
            {
                style = MeasuredIn.TextStyleTable[TextStyleName];
            }

            return style;
        }

        /// <summary>
        /// The font, and the big font beside it, the words are laid out in; false where they are not laid out. A style of a width
        /// factor other than 1 or an oblique angle lays out the words of a table's <paramref name="cell"/> alone.
        /// </summary>
        internal bool TryLayingFont(out DxfFont font, out DxfFonts.Big big, bool cell = false) =>
            TryColumnFont(out font, out big, cell) && OneColumn();

        // The font as TryLayingFont gives it, in columns or not.
        private bool TryColumnFont(out DxfFont font, out DxfFonts.Big big, bool cell = false)
        {
            font = null;
            big = null;

            DxfFonts fonts = LayingFonts();

            if (fonts == null)
            {
                return false;
            }

            DxfTextStyleTableRecord style = LayingStyle();

            if (style == null || (!cell && (!Same(style.XScale, 1.0) || style.ObliquingAngle != 0.0)))
            {
                return false;
            }

            font = fonts.FontOf(style, out big);
            return font != null;
        }

        /// <summary>
        /// Gets or sets how far the MTEXT is turned, as AutoCAD's <c>Rotation</c>: in radians from the x axis of the system of
        /// its normal's plane, from nought up to 2 pi; read from its direction (11) where it has one, which wins, else from its
        /// angle (50, in degrees), else, where it has neither, that of the world's x axis put into its plane, as AutoCAD 2021
        /// reads it: pi on the normal (0, 0, -1). An annotative MTEXT's is that of the direction of the context it is read at (its 10, 20, 30),
        /// as <see cref="Location"/> says.
        /// </summary>
        /// <value>Set, written as the record has it: as its direction where it has one, as its angle too where it has that; an
        /// annotative one's into the context it is read at as a direction, and into its record so where that is the default.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public double Rotation
        {
            get
            {
                if (
                    Shown(out ContextGroups shown) != null
                    && shown.Has(MTextContext.AlongX)
                    && shown.Has(MTextContext.AlongY)
                )
                {
                    GeoVector3 along = Plane(
                        Normal,
                        new GeoVector3(
                            shown.Value(MTextContext.AlongX, 0.0),
                            shown.Value(MTextContext.AlongY, 0.0),
                            shown.Value(MTextContext.AlongZ, 0.0)
                        )
                    );
                    return Turn(Math.Atan2(along.Y, along.X));
                }

                if (HasDirection())
                {
                    GeoVector3 direction = Plane(Normal, Point(11, Origin).ToVector());
                    return Turn(Math.Atan2(direction.Y, direction.X));
                }

                if (Value(50) == null)
                {
                    GeoVector3 normal = Normal;
                    GeoVector3 along = Plane(normal, AlongWorldX(normal));
                    return Turn(Math.Atan2(along.Y, along.X));
                }

                return Turn(Number(50, 0.0) * (Math.PI / 180.0));
            }
            set
            {
                Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

                if (!Same(value, Rotation))
                {
                    ShownContexts contexts = Shown(out ContextGroups shown);

                    Carried(() =>
                    {
                        if (contexts == null || contexts.ShownIsDefault)
                        {
                            Set(Turned(Normal, value, HasDirection(), Value(50) != null || !HasDirection()));
                        }

                        if (contexts != null)
                        {
                            WriteDirection(shown, World(Normal, new GeoVector3(Math.Cos(value), Math.Sin(value), 0.0)));
                        }
                    });
                }
            }
        }

        /// <summary>
        /// Gets or sets the direction of the MTEXT (groups 11, 21, 31), as AutoCAD's <c>Direction</c>: in world
        /// coordinates, of unit length; where the record gives none, the x axis of the system of its plane turned by its angle (50);
        /// where it gives no angle either, the world's x axis (1, 0, 0) whatever its normal, as AutoCAD 2021 gives it. It need
        /// not lie in the plane of the <see cref="Normal"/>: the words are turned by <see cref="Rotation"/> in the plane, so that
        /// one of no direction on the normal (0.6, 0, -0.8) gives (1, 0, 0) and reads along (0.8, 0, 0.6), and on the normal
        /// (1, 0, 0), whose plane holds no part of the world's x axis, along the plane's x axis (0, 1, 0).
        /// An annotative MTEXT's is that of the context it is read at (its 10, 20, 30), as <see cref="Location"/> says.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length; the angle (50) the record has, written to agree.</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public GeoVector3 Direction
        {
            get =>
                ContextDirection(out GeoVector3 shown) ? shown
                : !HasDirection() && Value(50) == null ? new GeoVector3(1.0, 0.0, 0.0)
                : OwnDirection;
            set
            {
                GeoVector3 now = Direction;

                // The direction it reads, given back, changes nothing: made of unit length a second time it may not be the same to the bit.
                if (Same(value.X, now.X) && Same(value.Y, now.Y) && Same(value.Z, now.Z))
                {
                    return;
                }

                double length = value.Length;

                if (!value.IsValid || !(length > 0.0) || double.IsInfinity(length))
                {
                    throw new ArgumentException(
                        "A direction has to be of finite numbers and some length: " + value + " is not.",
                        nameof(value)
                    );
                }

                GeoVector3 unit = DxfOcsTransform.Normalized(value);

                if (Same(unit.X, now.X) && Same(unit.Y, now.Y) && Same(unit.Z, now.Z))
                {
                    return;
                }

                GeoVector3 plane = Plane(Normal, unit);
                var groups = new List<KeyValuePair<int, string>>(
                    PointChanges(11, new GeoPoint3(unit.X, unit.Y, unit.Z), Origin)
                );

                if (Value(50) != null)
                {
                    groups.Add(
                        new KeyValuePair<int, string>(
                            50,
                            Numbers.Exact(Math.Atan2(plane.Y, plane.X) * (180.0 / Math.PI) + 0.0)
                        )
                    );
                }

                ShownContexts contexts = Shown(out ContextGroups shown);

                Carried(() =>
                {
                    if (contexts == null || contexts.ShownIsDefault)
                    {
                        Set(groups.ToArray());
                    }

                    WriteDirection(shown, unit);
                });
            }
        }

        /// <summary>The direction of the context an annotative MTEXT is read at; false where it is read from its record.</summary>
        private bool ContextDirection(out GeoVector3 direction)
        {
            if (
                Shown(out ContextGroups shown) != null
                && shown.Has(MTextContext.AlongX)
                && shown.Has(MTextContext.AlongY)
            )
            {
                direction = DxfOcsTransform.Normalized(
                    new GeoVector3(
                        shown.Value(MTextContext.AlongX, 0.0),
                        shown.Value(MTextContext.AlongY, 0.0),
                        shown.Value(MTextContext.AlongZ, 0.0)
                    )
                );
                return true;
            }

            direction = default;
            return false;
        }

        /// <summary>
        /// The direction the words are laid along: <see cref="Direction"/>, but for an MTEXT of neither direction nor angle
        /// the world's x axis put into its plane, which AutoCAD 2021 explodes it along.
        /// </summary>
        internal GeoVector3 ReadingDirection => ContextDirection(out GeoVector3 shown) ? shown : OwnDirection;

        /// <summary>The direction an MTEXT of no contexts is drawn along, as <see cref="ReadingDirection"/> says.</summary>
        private GeoVector3 OwnDirection
        {
            get
            {
                if (HasDirection())
                {
                    return DxfOcsTransform.Normalized(Point(11, Origin).ToVector());
                }

                if (Value(50) == null)
                {
                    return AlongWorldX(Normal);
                }

                double angle = Number(50, 0.0) * (Math.PI / 180.0);
                return World(Normal, new GeoVector3(Math.Cos(angle), Math.Sin(angle), 0.0));
            }
        }

        /// <summary>
        /// The direction an MTEXT of no direction and no angle reads along on a normal, as AutoCAD 2021 reads it (check mirror-3
        /// GHM3A): the world's x axis put into the plane, of unit length; the x axis of the system of the plane where the plane
        /// holds no part of it.
        /// </summary>
        private static GeoVector3 AlongWorldX(GeoVector3 normal)
        {
            if (normal.X == 0.0)
            {
                return new GeoVector3(1.0, 0.0, 0.0);
            }

            double length = normal.Length;
            double across = normal.X / (length * length);
            var along = new GeoVector3(
                1.0 - across * normal.X + 0.0,
                -across * normal.Y + 0.0,
                -across * normal.Z + 0.0
            );
            double size = along.Length;
            return size > 1E-12 ? along.Divide(size) : World(normal, new GeoVector3(1.0, 0.0, 0.0));
        }

        /// <summary>Writes a direction into the context shown (its 10, 20, 30); nothing where there is none.</summary>
        private static void WriteDirection(ContextGroups shown, GeoVector3 direction)
        {
            if (shown != null)
            {
                shown.Write(MTextContext.AlongX, direction.X, MTextContext.AlongY, direction.Y);
                shown.Write(MTextContext.AlongZ, direction.Z);
            }
        }

        /// <summary>
        /// Gets or sets the point the MTEXT is held by (group 71), as AutoCAD's <c>Attachment</c>;
        /// <see cref="DxfAttachmentPoint.TopLeft"/> where the record gives none. An annotative MTEXT's is that of the context it
        /// is read at (its 70), as <see cref="Location"/> says: AutoCAD 2021 read one whose record says 1 and whose context of
        /// 1:1 says 5 as held by its middle (check D35b).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the point set is not one an MTEXT has, 1 to 9.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public DxfAttachmentPoint Attachment
        {
            get =>
                Shown(out ContextGroups shown) != null && shown.Has(MTextContext.Attached)
                    ? (DxfAttachmentPoint)(int)shown.Value(MTextContext.Attached, 1.0)
                    : OwnAttachment;
            set
            {
                if (value == Attachment)
                {
                    return;
                }

                if (value < DxfAttachmentPoint.TopLeft || value > DxfAttachmentPoint.BottomRight)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "An MTEXT is held by one of its nine points, 1 to 9."
                    );
                }

                ShownContexts contexts = Shown(out ContextGroups shown);

                if (contexts == null || contexts.ShownIsDefault || !shown.Has(MTextContext.Attached))
                {
                    SetWhole(71, (int)value, 1);
                }

                shown?.Write(MTextContext.Attached, (int)value);
            }
        }

        /// <summary>The attachment as the record gives it (71), as <see cref="Attachment"/> reads one of no contexts.</summary>
        private DxfAttachmentPoint OwnAttachment => (DxfAttachmentPoint)WholeNumber(71, 1);

        /// <summary>
        /// Gets or sets which way the lines follow one another (group 72), as AutoCAD's <c>FlowDirection</c>;
        /// <see cref="DxfFlowDirection.ByStyle"/> where the record gives none, as AutoCAD 2021 reads an MTEXT with no group 72
        /// (its entget of one from a file or <c>entmake</c> gives 72 5). Setting the direction the record is read as writes
        /// nothing; <see cref="DxfFlowDirection.LeftToRight"/> set on a record with no group 72 writes <c>72 1</c>, as AutoCAD
        /// writes it on the MTEXT of a LEADER.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the direction set is not one of AutoCAD's, 0 to 5.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public DxfFlowDirection FlowDirection
        {
            get => (DxfFlowDirection)WholeNumber(72, 5);
            set
            {
                if (value == FlowDirection)
                {
                    return;
                }

                if (value < DxfFlowDirection.NotSet || value > DxfFlowDirection.ByStyle)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A flow direction is one of AutoCAD's, 0 to 5."
                    );
                }

                SetWhole(72, (int)value, 5);
            }
        }

        /// <summary>
        /// Gets or sets how the spacing of the lines is taken (group 73), as AutoCAD's <c>LineSpacingStyle</c>;
        /// <see cref="DxfLineSpacingStyle.AtLeast"/> where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the style set is not one of AutoCAD's, 1 or 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public DxfLineSpacingStyle LineSpacingStyle
        {
            get => (DxfLineSpacingStyle)WholeNumber(73, 1);
            set
            {
                if (value == LineSpacingStyle)
                {
                    return;
                }

                if (value != DxfLineSpacingStyle.AtLeast && value != DxfLineSpacingStyle.Exactly)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A line spacing style is 1, at least, or 2, exactly."
                    );
                }

                SetWhole(73, (int)value, 1);
            }
        }

        /// <summary>
        /// Gets or sets the spacing of the lines against that of the text style (group 44), as AutoCAD's
        /// <c>LineSpacingFactor</c>; 1 where the record gives none.
        /// </summary>
        /// <value>Set, from 0.25 to 4, as AutoCAD takes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is outside 0.25 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public double LineSpacingFactor
        {
            get => Number(44, 1.0);
            set
            {
                if (Same(value, LineSpacingFactor))
                {
                    return;
                }

                if (!(value >= 0.25 && value <= 4.0))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A line spacing factor runs from 0.25 to 4, as AutoCAD takes it."
                    );
                }

                SetNumber(44, value, 1.0);
            }
        }

        internal override void NameStyleWhereStandardIsGone()
        {
            if (CurrentStyleInPlaceOfStandard(Value(7)) is string current)
            {
                Set(new KeyValuePair<int, string>(7, current));
            }
        }

        /// <summary>
        /// Gets or sets the name of the text style of the MTEXT (group 7), as AutoCAD's <c>TextStyleName</c>: as the style table
        /// names it, its escapes read as letters; <c>Standard</c> where the record gives none.
        /// </summary>
        /// <value>Set, the name of a style of the drawing's text style table, letters of either case the same, written as the
        /// table names it; any name for an MTEXT in no drawing, which <see cref="DxfBlockTableRecord.AppendEntity"/> checks. The
        /// style the MTEXT has changes nothing.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name is one AutoCAD does not take, or the drawing has no text style
        /// of it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public string TextStyleName
        {
            get
            {
                string name = DxfReader.NameOf(Value(7) ?? string.Empty);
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
                    string written = TextStyleToWrite(value, nameof(value));
                    List<DxfMText> columns = ColumnTexts();
                    Set(new KeyValuePair<int, string>(7, written));

                    // The MTEXTs of its later columns before R2018 take it too, as they take its height.
                    foreach (DxfMText column in columns)
                    {
                        column.TextStyleName = written;
                    }
                }
            }
        }

        /// <summary>The name of the text style the MTEXT names (group 7); null where it names none, which <see cref="TextStyleName"/> reads as Standard.</summary>
        internal string NamedTextStyle
        {
            get
            {
                string name = DxfReader.NameOf(Value(7) ?? string.Empty);
                return name.Length == 0 ? null : name;
            }
        }

        /// <summary>
        /// Gets or sets the text style of the MTEXT, as AutoCAD's <c>TextStyleId</c> gives its id: the record of
        /// <see cref="TextStyleName"/> in the text style table of the MTEXT's drawing; null where it has none of that name, or the
        /// MTEXT is in no drawing and was made in code.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the style set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the style set is erased, in no drawing, or of another drawing than the
        /// MTEXT's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public DxfTextStyleTableRecord TextStyle
        {
            get => TextStyleNamed(TextStyleName);
            set => TextStyleName = TextStyleOf(value, nameof(value));
        }

        /// <summary>
        /// Gets or sets the normal of the plane the MTEXT stands in (groups 210, 220, 230), as AutoCAD's <c>Normal</c>; of unit
        /// length, (0, 0, 1) where the record gives none.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length; the MTEXT keeps its location and reads along the
        /// x axis of the new plane, turned nought, as AutoCAD 2021 writes it: its direction, and its angle, written so where
        /// the record has them, and its direction written where it has neither and would otherwise read along the world's x
        /// axis (given (0, 0, -1), 11 of (-1, 0, 0), check mirror-3 GHM3C). The MTEXT at (10, 200, 0) turned 30 degrees given the normal (0, 0.6, 0.8) stays at (10, 200,
        /// 0) and reads along (-1, 0, 0) (check D35d). An annotative one's direction is written into the context it is read at,
        /// and into its record where that context is the default, its other contexts left as they are (check D35c).</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public GeoVector3 Normal
        {
            get => MNormal();
            set
            {
                KeyValuePair<int, string>[] normal = NormalChanges(value);

                if (normal.Length == 0)
                {
                    return;
                }

                double length = value.Length;
                GeoVector3 unit = Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);
                ShownContexts contexts = Shown(out ContextGroups shown);

                // Along the x axis of the new plane, annotative or not (check D35c, D35d); one of no direction and no angle is
                // given that direction where it would read along another, the world's x axis put into the plane, as AutoCAD
                // 2021 writes it (check mirror-3 GHM3C: 11 of (-1, 0, 0) on the normal (0, 0, -1)).
                GeoVector3 planeX = World(unit, new GeoVector3(1.0, 0.0, 0.0));
                GeoVector3 read = AlongWorldX(unit);
                bool direction =
                    contexts != null
                    || HasDirection()
                    || (
                        Value(50) == null
                        && (
                            Math.Abs(planeX.X - read.X) > 1E-12
                            || Math.Abs(planeX.Y - read.Y) > 1E-12
                            || Math.Abs(planeX.Z - read.Z) > 1E-12
                        )
                    );

                Carried(() =>
                {
                    Set(
                        contexts == null || contexts.ShownIsDefault
                            ? Join(normal, Turned(unit, 0.0, direction, Value(50) != null))
                            : normal
                    );
                    WriteDirection(shown, World(unit, new GeoVector3(1.0, 0.0, 0.0)));
                });
            }
        }

        /// <summary>Gets or sets whether a background is drawn behind the words (flag 1 of group 90), as AutoCAD's <c>BackgroundFill</c>.</summary>
        /// <value>
        /// Set on, the colour (63) and the scale (45) written where the record has none, as BYLAYER and 1.5, and from R2007 the
        /// transparency (441) as by layer: the values AutoCAD reads where they are not written, and without which AutoCAD 2021
        /// refuses the file. Set off, the colour of the drawing is off with it and the groups of the background (63, 45, 441,
        /// 421, 431) are taken out, which AutoCAD 2021 discards the drawing for; a frame alone in R2018 keeps them. A DXF of
        /// R2000 and a new drawing of R2000 hold the mask in the extended data of ACAD (<c>ACAD_MTEXT_BBRT</c>), where AutoCAD
        /// 2021 reads and writes it: a mask they hold is read, changed and set off there, and an MTEXT with none there, or whose
        /// mask has been set off, is given one there, as AutoCAD 2021 gives one.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2000 (AC1015).</exception>
        public bool BackgroundFill
        {
            get => (MaskFlags() & 1) != 0;
            set => SetFill(1, value);
        }

        /// <summary>Gets or sets whether the background takes the colour of the drawing's background (flag 2 of group 90), as AutoCAD's <c>UseBackgroundColor</c>.</summary>
        /// <value>Set on, <see cref="BackgroundFill"/> is set on with it (flags 1 and 2), and the colour, scale and
        /// transparency are written where the record has none.</value>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2000 (AC1015).</exception>
        public bool UseBackgroundColor
        {
            get => (MaskFlags() & 2) != 0;
            set => SetFill(2, value);
        }

        /// <summary>
        /// Gets or sets how far the background reaches past the words, against their height (group 45), as AutoCAD's
        /// <c>BackgroundScaleFactor</c>; 1.5 where the record gives none, as AutoCAD gives it.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is outside 1 to 5, as AutoCAD takes it.</exception>
        /// <remarks>Set to another value than the one read, <see cref="BackgroundFill"/> is turned on with it, as AutoCAD 2021
        /// turns it on; the value read, set again, changes nothing.</remarks>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2000 (AC1015).</exception>
        public double BackgroundScaleFactor
        {
            get =>
                Numbers.TryRead(Background(45), out double factor) && Guard.IsFinite(factor)
                    ? factor
                    : BordersScale() ?? 1.5;
            set
            {
                if (!Same(value, BackgroundScaleFactor))
                {
                    if (!(value >= 1.0 && value <= 5.0))
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(value),
                            value,
                            "A background scale factor runs from 1 to 5, as AutoCAD takes it."
                        );
                    }

                    ChangeMask(() =>
                    {
                        Since(1018, "background of an MTEXT");
                        MaskOn();
                        SetNumber(45, value, 1.5);
                        ScaleBorders(value);
                    });
                }
            }
        }

        /// <summary>
        /// Gets or sets the colour of the background (group 63, and 421 for red, green and blue, 431 for its book's name), as
        /// AutoCAD's <c>BackgroundFillColor</c>; null where the record gives none.
        /// </summary>
        /// <value>Set, a colour of the index, a true colour, BYBLOCK (the index 0) or BYLAYER (256): the index written, and the
        /// red, green and blue of a true colour with it, as <see cref="DxfEntity.Color"/> writes them; AutoCAD 2021 takes each and
        /// writes 63 as 0 for BYBLOCK and 256 for BYLAYER. Null takes them out, but for the index 256, BYLAYER, kept while
        /// the background is on. A colour set turns <see cref="BackgroundFill"/> on with it, as AutoCAD 2021 turns it on.</value>
        /// <exception cref="ArgumentException">Thrown when the colour set is of no index or true colour, BYBLOCK or BYLAYER.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2000 (AC1015).</exception>
        public DxfColor BackgroundFillColor
        {
            get
            {
                int? index = WholeOf(Background(63));
                int? rgb = WholeOf(Background(421));

                if (rgb.HasValue)
                {
                    return DxfColor.OfRgb(rgb.Value & 0xFFFFFF, Background(431), index);
                }

                return index.HasValue ? DxfColor.OfIndex(index.Value) : null;
            }
            set
            {
                if (Equals(value, BackgroundFillColor))
                {
                    return;
                }

                if (value == null)
                {
                    ChangeMask(() =>
                    {
                        // A background on keeps its 63, BYLAYER, which AutoCAD refuses the file without.
                        string index = HasBackgroundGroups(Fill()) ? "256" : null;
                        Set(
                            new KeyValuePair<int, string>(63, index),
                            new KeyValuePair<int, string>(421, null),
                            new KeyValuePair<int, string>(431, null)
                        );
                    });
                    return;
                }

                if (!value.IsByAci && !value.IsByColor && !value.IsByBlock && !value.IsByLayer)
                {
                    throw new ArgumentException(
                        "A background is of a colour of the index, a true colour, BYBLOCK or BYLAYER: "
                            + value.ColorMethod
                            + " is neither.",
                        nameof(value)
                    );
                }

                ChangeMask(() =>
                {
                    Since(1018, "background of an MTEXT");
                    MaskOn();
                    Set(
                        new KeyValuePair<int, string>(63, value.ColorIndex.ToString(CultureInfo.InvariantCulture)),
                        new KeyValuePair<int, string>(
                            421,
                            value.IsByColor ? value.ColorValue.ToString(CultureInfo.InvariantCulture) : null
                        ),
                        new KeyValuePair<int, string>(431, value.IsByColor ? value.ColorName : null)
                    );
                });
            }
        }

        /// <summary>
        /// Gets or sets how the MTEXT is set in columns, as AutoCAD's <c>ColumnType</c>: from its embedded object from R2018 (group
        /// 71), else from its extended data of ACAD (75), as ezdxf reads them; <see cref="DxfColumnType.NoColumns"/> where it
        /// gives none. In a file older than R2007 (AC1021), which brought columns, the extended data are columns only with the
        /// MTEXTs of the later columns they link (<c>ACAD_MTEXT_COLUMNS</c>), as AutoCAD and ezdxf write them: AutoCAD 2021 read
        /// three MTEXTs of R2000 given the column data alone, two static columns 50 wide among them, as of no columns, each 50
        /// wide (<see cref="Width"/>), the one of a defined height of 15 that high (<see cref="Height"/>).
        /// </summary>
        /// <value>
        /// Set, the columns written in the form of the file's version, as AutoCAD writes them: from R2018 (AC1032) the MTEXT's
        /// embedded object (group 101 on), before it the extended data of ACAD, between <c>ACAD_MTEXT_COLUMN_INFO_BEGIN</c> and
        /// <c>_END</c>, with <c>ACAD_MTEXT_DEFINED_HEIGHT</c>; the other form, where the record has it, taken out. An MTEXT of no
        /// columns given some has one column as wide as its <see cref="Width"/>, with no gutter, of auto height where they are
        /// dynamic; <see cref="SetStaticColumns"/> and <see cref="SetDynamicColumns"/> give the rest at once.
        /// An annotative MTEXT's columns, this and the members below, are those of the context it is shown at, as AutoCAD 2021
        /// keeps them: three 60 wide at 1:1 can be two 70 wide at 1:2. They are read from the context and set there, its
        /// record given no embedded object of its own.
        /// <see cref="DxfColumnType.NoColumns"/> takes the columns out, the linked MTEXTs of the columns of a file before R2018
        /// (<c>ACAD_MTEXT_COLUMNS</c>) left as MTEXTs of their own, their words where they stand.
        /// </value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the type set is not one of AutoCAD's, 0 to 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or given columns in a file older than R2007
        /// with no MTEXTs of its later columns linked, which the library does not make.</exception>
        public DxfColumnType ColumnType
        {
            get => Columns().Type;
            set
            {
                if (value == ColumnType)
                {
                    return;
                }

                if (value < DxfColumnType.NoColumns || value > DxfColumnType.DynamicColumns)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A column type is one of AutoCAD's, 0 to 2."
                    );
                }

                if (value != DxfColumnType.NoColumns)
                {
                    CheckColumnsWritable();
                }

                ColumnSet columns = Columns();

                if (columns.Type == DxfColumnType.NoColumns && value != DxfColumnType.NoColumns)
                {
                    columns.Count = Math.Max(columns.Count, 1);
                    columns.Width = columns.Width > 0.0 ? columns.Width : ShownWidth();
                    columns.Auto = value == DxfColumnType.DynamicColumns;
                }

                columns.Type = value;
                WriteColumns(columns.Pad(Height));
            }
        }

        /// <summary>
        /// Gets or sets how many columns the MTEXT has (group 72 of its embedded object, 76 of its extended data), as AutoCAD's
        /// <c>ColumnCount</c>: written as group 72 in R2018 (including dynamic columns of auto height, as AutoCAD 2021 writes
        /// it), and where an older file's embedded object gives 0, worked out from the width of all the columns (42) as ezdxf
        /// works it out; nought where the MTEXT has no columns.
        /// </summary>
        /// <value>Set, 1 or more, written as <see cref="ColumnType"/> says, the MTEXT's <see cref="Width"/> made to agree, as
        /// <see cref="SetStaticColumns"/> makes it; columns of their own heights given one of the MTEXT's <see cref="Height"/> for
        /// each column added.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the count set is below 1.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or has no columns: give it some first.</exception>
        public int ColumnCount
        {
            get => Columns().Count;
            set
            {
                if (value == ColumnCount)
                {
                    return;
                }

                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "An MTEXT in columns has 1 column or more."
                    );
                }

                ColumnSet columns = WithColumns();
                columns.Count = value;
                SetSpan(columns);
                WriteColumns(columns.Pad(Height));
            }
        }

        /// <summary>Gets or sets how wide each column is (group 44 of its embedded object, 48 of its extended data), as AutoCAD's <c>ColumnWidth</c>; nought where it gives none.</summary>
        /// <value>Set, a finite number above nought, written as <see cref="ColumnType"/> says, the MTEXT's <see cref="Width"/> made
        /// to agree, as <see cref="SetStaticColumns"/> makes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the width set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or has no columns: give it some first.</exception>
        public double ColumnWidth
        {
            get => Columns().Width;
            set
            {
                if (Same(value, ColumnWidth))
                {
                    return;
                }

                Guard.Positive(value, nameof(value), "The width of a column has to be a finite number above nought.");
                ColumnSet columns = WithColumns();
                columns.Width = value;
                SetSpan(columns);
                WriteColumns(columns);
            }
        }

        /// <summary>Gets or sets the space between the columns (group 45 of its embedded object, 49 of its extended data), as AutoCAD's <c>ColumnGutterWidth</c>; nought where it gives none.</summary>
        /// <value>Set, a finite number of nought or more, written as <see cref="ColumnType"/> says, the MTEXT's <see cref="Width"/>
        /// made to agree, as <see cref="SetStaticColumns"/> makes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the width set is below nought or not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or has no columns: give it some first.</exception>
        public double ColumnGutterWidth
        {
            get => Columns().Gutter;
            set
            {
                if (Same(value, ColumnGutterWidth))
                {
                    return;
                }

                Guard.NonNegative(
                    value,
                    nameof(value),
                    "The gutter between columns has to be a finite number of nought or more."
                );
                ColumnSet columns = WithColumns();
                columns.Gutter = value;
                SetSpan(columns);
                WriteColumns(columns);
            }
        }

        /// <summary>
        /// Gets or sets whether the columns are all of one height, the MTEXT's <see cref="Height"/> (group 73 of its embedded
        /// object, 79 of its extended data), as AutoCAD's <c>ColumnAutoHeight</c>; false where it gives none.
        /// </summary>
        /// <value>Set, written as <see cref="ColumnType"/> says; dynamic columns set to heights of their own given the MTEXT's
        /// <see cref="Height"/> each, to be changed by <see cref="SetColumnHeight"/>.</value>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or has no columns: give it some first.</exception>
        public bool ColumnAutoHeight
        {
            get => Columns().Auto;
            set
            {
                if (value == ColumnAutoHeight)
                {
                    return;
                }

                ColumnSet columns = WithColumns();
                columns.Auto = value;
                WriteColumns(columns.Pad(Height));
            }
        }

        /// <summary>Gets or sets whether the columns run from right to left (group 74 of its embedded object, 78 of its extended data), as AutoCAD's <c>ColumnFlowReversed</c>; false where it gives none.</summary>
        /// <value>Set, written as <see cref="ColumnType"/> says.</value>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or has no columns: give it some first.</exception>
        public bool ColumnFlowReversed
        {
            get => Columns().Reversed;
            set
            {
                if (value == ColumnFlowReversed)
                {
                    return;
                }

                ColumnSet columns = WithColumns();
                columns.Reversed = value;
                WriteColumns(columns);
            }
        }

        /// <summary>
        /// Gets the height of a column (the groups 46 of its embedded object, the 1040 after a 50 of its extended data), as
        /// AutoCAD's <c>GetColumnHeight</c>: for columns of their own heights; nought for one the MTEXT gives no height.
        /// </summary>
        /// <param name="index">The column, from nought.</param>
        /// <returns>Its height.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is below nought.</exception>
        public double GetColumnHeight(int index)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "A column is counted from nought.");
            }

            List<double> heights = Columns().Heights;
            return index < heights.Count ? heights[index] : 0.0;
        }

        /// <summary>
        /// Sets the height of a column of dynamic columns of their own heights, as AutoCAD's <c>SetColumnHeight</c>: the 46 of
        /// its place in the embedded object from R2018, the 1040 of its place after the 50 of the extended data of ACAD before.
        /// Columns of one height take the MTEXT's <see cref="Height"/> instead.
        /// </summary>
        /// <param name="index">The column, from nought to <see cref="ColumnCount"/> less one.</param>
        /// <param name="height">Its height, a finite number of nought or more.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not that of a column, or the height is below
        /// nought or not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or its columns are not dynamic ones of
        /// their own heights.</exception>
        public void SetColumnHeight(int index, double height)
        {
            Guard.NonNegative(
                height,
                nameof(height),
                "The height of a column has to be a finite number of nought or more."
            );
            ColumnSet columns = Columns();

            if (columns.Type != DxfColumnType.DynamicColumns || columns.Auto)
            {
                throw new InvalidOperationException(
                    "Only dynamic columns of their own heights (ColumnAutoHeight false) have a height each: the others take the MTEXT's Height."
                );
            }

            if (index < 0 || index >= columns.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    index,
                    "The MTEXT has "
                        + columns.Count.ToString(CultureInfo.InvariantCulture)
                        + " columns, counted from nought."
                );
            }

            if (index < columns.Heights.Count && Same(columns.Heights[index], height))
            {
                return;
            }

            columns.Pad(OwnHeight).Heights[index] = height;
            WriteColumns(columns);
        }

        /// <summary>
        /// Sets the MTEXT in static columns, as AutoCAD's <c>SetStaticColumns</c>: as many columns as given, each as wide as
        /// given and as high as the MTEXT's <see cref="Height"/>, a gutter between them; written as <see cref="ColumnType"/>
        /// says, the MTEXT's group 41 (and 40 of its embedded object) made the width of all the columns with their gutters from
        /// R2018, and a column's before it, as AutoCAD 2021 writes it: two columns 50 wide with a gutter of 10 give an MTEXT of
        /// R2018 41 110, and one of R2007 or R2000 41 50, each read as 110 wide (<see cref="Width"/>). Three columns 12.5 wide
        /// with gutters of 2.5 take 42.5 across.
        /// </summary>
        /// <param name="width">How wide each column is, a finite number above nought.</param>
        /// <param name="gutter">The space between two columns, a finite number of nought or more.</param>
        /// <param name="count">How many columns, 1 or more.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a width is outside what it takes, or the count is below 1.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or of a file older than R2007 with no MTEXTs
        /// of its later columns linked, which AutoCAD 2021 reads as of no columns.</exception>
        public void SetStaticColumns(double width, double gutter, int count)
        {
            Guard.Positive(width, nameof(width), "The width of a column has to be a finite number above nought.");
            Guard.NonNegative(
                gutter,
                nameof(gutter),
                "The gutter between columns has to be a finite number of nought or more."
            );

            if (count < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(count),
                    count,
                    "An MTEXT in columns has 1 column or more."
                );
            }

            CheckColumnsWritable();
            ColumnSet columns = Columns();
            columns.Type = DxfColumnType.StaticColumns;
            columns.Width = width;
            columns.Gutter = gutter;
            columns.Count = count;
            columns.Auto = false;
            columns.Heights.Clear();
            SetSpan(columns);
            WriteColumns(columns);
        }

        /// <summary>
        /// Sets the MTEXT in dynamic columns, as AutoCAD's <c>SetDynamicColumns</c>: columns as wide as given, a gutter between
        /// them, which AutoCAD fills with the words as they flow; all as high as the MTEXT's <see cref="Height"/> where their
        /// height is automatic, else each of its own, given the MTEXT's <see cref="Height"/> to start with and set by
        /// <see cref="SetColumnHeight"/>. The count of columns is kept, 1 where the MTEXT had none; written as
        /// <see cref="ColumnType"/> says, the MTEXT's <see cref="Width"/> made to agree, as <see cref="SetStaticColumns"/> makes
        /// it: that of the columns the MTEXT counts, as AutoCAD counts those the words fill only as it lays them out.
        /// </summary>
        /// <param name="width">How wide each column is, a finite number above nought.</param>
        /// <param name="gutter">The space between two columns, a finite number of nought or more.</param>
        /// <param name="autoHeight">Whether the columns are all of one height.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a width is outside what it takes.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or of a file older than R2007 with no MTEXTs
        /// of its later columns linked, which AutoCAD 2021 reads as of no columns.</exception>
        public void SetDynamicColumns(double width, double gutter, bool autoHeight)
        {
            Guard.Positive(width, nameof(width), "The width of a column has to be a finite number above nought.");
            Guard.NonNegative(
                gutter,
                nameof(gutter),
                "The gutter between columns has to be a finite number of nought or more."
            );
            CheckColumnsWritable();
            ColumnSet columns = Columns();
            columns.Type = DxfColumnType.DynamicColumns;
            columns.Width = width;
            columns.Gutter = gutter;
            columns.Count = Math.Max(columns.Count, 1);
            columns.Auto = autoHeight;
            SetSpan(columns);
            WriteColumns(columns.Pad(Height));
        }

        /// <summary>
        /// Gets or sets the distance from one line of the MTEXT to the next, as AutoCAD's <c>LineSpaceDistance</c>: the
        /// <see cref="LineSpacingFactor"/> times single spacing, which is 5/3 of the <see cref="TextHeight"/>, as AutoCAD spaces
        /// lines: 5 for letters 3 high at a factor of 1.
        /// </summary>
        /// <value>Set, written as the factor that gives it, which runs from 0.25 to 4: from 1.25 to 20 for letters 3 high.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance set is not a finite number, or gives a factor outside 0.25 to 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        public double LineSpaceDistance
        {
            get => LineSpacingFactor * TextHeight * SingleSpacing;
            set
            {
                if (Same(value, LineSpaceDistance))
                {
                    return;
                }

                Guard.Finite(value, nameof(value), "A line spacing has to be a finite number.");
                double factor = value / (TextHeight * SingleSpacing);

                if (!(factor >= 0.25 && factor <= 4.0))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A line spacing runs from 0.25 to 4 times single spacing, 5/3 of the height of the letters."
                    );
                }

                LineSpacingFactor = factor;
            }
        }

        /// <summary>
        /// Gets or sets whether a frame is drawn about the MTEXT (flag 16 of group 90), as AutoCAD's <c>ShowBorders</c>: the
        /// text frame of AutoCAD 2016 on, drawn in the colour of the words, as ezdxf reads and writes it. Also true where a
        /// file older than R2018 keeps the frame in the extended data of ACAD (<c>ACAD_MTEXT_TEXT_BORDERS</c>), as AutoCAD 2021
        /// saves it; set off, that data and the polyline it names as the border are taken out.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2004 (AC1018).</exception>
        public bool ShowBorders
        {
            get => (Fill() & 16) != 0;
            set => SetFill(16, value);
        }

        /// <summary>
        /// Gets or sets how see-through the background of the MTEXT is (group 441), as AutoCAD's <c>BackgroundTransparency</c>:
        /// written as group 440 of an entity is, 0x02000000 and the alpha for an alpha, 0x01000000 for by block; by layer where
        /// the record gives none. AutoCAD and BricsCAD keep it but draw nothing by it, as ezdxf notes.
        /// </summary>
        /// <value>Set, by layer taking the group out; another turns <see cref="BackgroundFill"/> on with it, as AutoCAD 2021
        /// turns it on.</value>
        /// <exception cref="ArgumentException">Thrown when the transparency set is of no method AutoCAD writes.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or set in a file older than R2007 (AC1021).</exception>
        public DxfTransparency BackgroundTransparency
        {
            get
            {
                int raw = WholeOf(Background(441)) ?? 0;

                switch ((raw >> 24) & 0xFF)
                {
                    case 2:
                        return new DxfTransparency((byte)(raw & 0xFF));
                    case 1:
                        return new DxfTransparency(DxfTransparencyMethod.ByBlock);
                    default:
                        return new DxfTransparency(DxfTransparencyMethod.ByLayer);
                }
            }
            set
            {
                if (value == BackgroundTransparency)
                {
                    return;
                }

                string raw;

                switch (value.Method)
                {
                    case DxfTransparencyMethod.ByLayer:
                        raw = null;
                        break;
                    case DxfTransparencyMethod.ByBlock:
                        raw = 0x01000000.ToString(CultureInfo.InvariantCulture);
                        break;
                    case DxfTransparencyMethod.ByAlpha:
                        raw = (0x02000000 | value.Alpha).ToString(CultureInfo.InvariantCulture);
                        break;
                    default:
                        throw new ArgumentException(
                            "A transparency is by layer, by block or of an alpha: "
                                + value.Method
                                + " is none of them.",
                            nameof(value)
                        );
                }

                Since(1021, "transparency of an MTEXT's background");

                if (raw != null)
                {
                    MaskOn();
                }

                Set(new KeyValuePair<int, string>(441, raw));
            }
        }

        /// <summary>
        /// Holds the MTEXT by another of its points where it stands, as AutoCAD's <c>SetAttachmentMovingLocation</c>: its
        /// <see cref="Attachment"/> set and its <see cref="Location"/> moved to that point of its box, so that the words stay
        /// where they are. The box is as wide as the group 41 (<see cref="Width"/>, but a column's before R2018 for an MTEXT in
        /// columns), the <see cref="ActualWidth"/> where the MTEXT does not wrap, and
        /// <see cref="ActualHeight"/> high, as the file writes them, along its <see cref="Direction"/> and up from it in its
        /// plane: the MTEXT 40 wide held at its top left at (20, 40, 0), held at its top centre, stands at (40, 40, 0). An
        /// annotative MTEXT's box is as wide as the context it is read at says (<see cref="Width"/>), and its location and
        /// attachment are written as <see cref="Location"/> and <see cref="Attachment"/> write them, as AutoCAD 2021 writes them:
        /// the MTEXT read at (14, 44) at 1:1, 30 wide and held by its middle, held by its middle left, stands at (1.01, 36.5),
        /// its context of 1:2 left as it was (check D35c).
        /// </summary>
        /// <param name="value">The point to hold it by, one of the nine of an MTEXT.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the point is not one an MTEXT has, 1 to 9.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased, or the move needs a width or height the
        /// file does not give: an MTEXT with no width (41) and no width of its words (42), or no height of its words (43).</exception>
        public void SetAttachmentMovingLocation(DxfAttachmentPoint value)
        {
            if (value < DxfAttachmentPoint.TopLeft || value > DxfAttachmentPoint.BottomRight)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "An MTEXT is held by one of its nine points, 1 to 9."
                );
            }

            DxfAttachmentPoint now = Attachment;

            if (value == now || now < DxfAttachmentPoint.TopLeft || now > DxfAttachmentPoint.BottomRight)
            {
                Attachment = value;
                return;
            }

            int across = ((int)value - 1) % 3 - ((int)now - 1) % 3;
            int down = ((int)value - 1) / 3 - ((int)now - 1) / 3;
            ShownContexts contexts = Shown(out _);
            double wrap = contexts == null ? WrapWidth : ShownWidth();
            double width =
                wrap > 0.0 ? wrap
                : Value(42) != null ? ActualWidth
                : double.NaN;
            double height = Value(43) != null ? ActualHeight : double.NaN;

            if (across != 0 && double.IsNaN(width))
            {
                throw new InvalidOperationException(
                    "The MTEXT gives no width (41) nor width of its words (42) to move it across by."
                );
            }

            if (down != 0 && double.IsNaN(height))
            {
                throw new InvalidOperationException(
                    "The MTEXT gives no height of its words (43) to move it up or down by."
                );
            }

            GeoVector3 along = ReadingDirection;
            GeoVector3 up = DxfOcsTransform.Cross(Normal, along);
            GeoVector3 shift = new GeoVector3(0.0, 0.0, 0.0);

            if (across != 0)
            {
                shift = shift.Add(along.Multiply(across * width / 2.0));
            }

            if (down != 0)
            {
                shift = shift.Add(up.Multiply(-down * height / 2.0));
            }

            GeoPoint3 location = Location;
            var moved = new GeoPoint3(location.X + shift.X, location.Y + shift.Y, location.Z + shift.Z);

            if (contexts == null)
            {
                Set(
                    Join(
                        PointChanges(10, moved, Origin),
                        new[] { new KeyValuePair<int, string>(71, ((int)value).ToString(CultureInfo.InvariantCulture)) }
                    )
                );
                return;
            }

            // An annotative one's are written into the context it is shown at, and its record where that is the default (check D35c).
            Location = moved;
            Attachment = value;
        }

        /// <summary>
        /// Moves, turns, scales or mirrors the MTEXT, as AutoCAD's <c>TransformBy</c> does, and as ezdxf's <c>transform()</c>
        /// carries one: its location and direction carried, its angle (50) given up for its direction, its height the stretch of
        /// its upright square to its direction, its width the stretch of its direction, the heights <c>\H</c> of its words scaled
        /// with it, its normal carried. Turned or mirrored, not scaled, its height and width are left as they were, a direction
        /// along the world's x axis (1, 0, 0) is not written, whether the record gave one or not (an MTEXT along x mirrored across
        /// a level line, of normal (0, 0, -1), reads along (1, 0, 0) with no 11, check mirror-3 GHM3B; one turned 25 degrees about y
        /// is written with its direction, (0.906, 0, -0.423), check mirror-9), and its normal is left
        /// out where it is the drawing's own, as AutoCAD 2021 writes them. A scale unlike along its direction and its upright stretches its box, as ezdxf stretches
        /// it; one that leans them is refused, an MTEXT having no lean. The height of its box (46) is stretched as its upright
        /// is, in columns or not: scaled by 2 about the origin, the MTEXT in a box 20 high is in one 40 high, as AutoCAD 2021
        /// scales it (check D35c). An annotative one's contexts are carried with it, each
        /// its location and direction, its width and box stretched, as AutoCAD 2021 carries them: scaled by 2 about the origin,
        /// the context of 1:2 at (60, 44), 80 wide in a box 40, went to (120, 88), 160 by 80 (check D35b).
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation flattens the MTEXT, or shears it: its direction and
        /// upright no longer square.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            // The identity leaves the MTEXT as it is: its angle is not turned into a direction.
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            // A mirror keeps the words readable, as AutoCAD 2021's TransformBy keeps them: the MTEXT is turned over about its point
            // before the mirror, across its upright or its baseline, and the point it is held by turned over with it, in the record
            // and in every context of an annotative one.
            if (transform.GetDeterminant() < 0.0 && TurnedOver(transform, out GeoTransform3 turn, out bool across))
            {
                Move(transform.Multiply(turn), transform);
                TurnAttachments(across);
                return;
            }

            Move(transform, transform);
        }

        /// <summary>
        /// The turn-over a mirror gives an MTEXT so that its words stay readable, as AutoCAD 2021's <c>TransformBy</c> does it
        /// (probed in its console on 8 MTEXTs of the planes (0, 0, 1), (0, 1, 0), (1, 1, 1) and (0, 0, -1) under 6 mirrors, and
        /// on 18 annotative ones of 3 planes): a
        /// reflection about its point, across its upright (the plane square to its direction) where its direction mirrored and
        /// reversed reads in the half of the circle it reads in now, else across its baseline (the plane square to its
        /// upright); mirrored after it, the transformation is a turn and a move, so that the new direction is the mirror's
        /// image reversed in the one case and the image in the other, the new normal the mirror's image of the normal, and the
        /// point the MTEXT is held by carried to the opposite side of its box, left for right or top for bottom
        /// (<see cref="TurnAttachments"/>). An MTEXT along
        /// x held by its top left, mirrored across x = 40, reads along (1, 0, 0) from the mirrored point, held by its top
        /// right, still of normal (0, 0, 1); across the line through (20, 5) and (10, 20) it reads along (0.385, -0.923). The
        /// contexts of an annotative one (its point is theirs) are turned as the record is.
        /// </summary>
        private bool TurnedOver(GeoTransform3 mirror, out GeoTransform3 turn, out bool across)
        {
            turn = null;
            across = false;
            GeoVector3 along = HasDirection() ? Point(11, Origin).ToVector() : OwnDirection;
            GeoVector3 upright = DxfOcsTransform.Cross(Normal, along);

            if (!(along.Length > 0.0) || !(upright.Length > 0.0))
            {
                return false;
            }

            along = along.Divide(along.Length);
            upright = upright.Divide(upright.Length);
            across = DxfOcsTransform.AcrossUpright(along, Normal, mirror);
            GeoPoint3 at = Point(10, Origin);
            turn = GeoTransform3.Mirror(new GeoPlane3(at, across ? along : upright));
            return true;
        }

        /// <summary>The point an MTEXT is held by (1 to 9) once it is turned over across its upright (left for right) or its baseline (top for bottom); any other number as it is.</summary>
        private static int Held(int attachment, bool across)
        {
            if (attachment < 1 || attachment > 9)
            {
                return attachment;
            }

            int column = (attachment - 1) % 3;
            int row = (attachment - 1) / 3;
            return across ? (row * 3) + (2 - column) + 1 : ((2 - row) * 3) + column + 1;
        }

        /// <summary>Turns the point the MTEXT is held by over, in its record (71) and in each context it holds (70), as <see cref="TurnedOver"/> says.</summary>
        private void TurnAttachments(bool across)
        {
            ShownContexts contexts = Shown(out _);
            SetWhole(71, Held((int)OwnAttachment, across), 1);

            if (contexts == null)
            {
                return;
            }

            foreach (DxfItem item in contexts.All)
            {
                ContextGroups context = ContextGroups.Read(item, MTextContext.Codes, false);

                if (context.Has(MTextContext.Attached))
                {
                    context.Write(MTextContext.Attached, Held((int)context.Value(MTextContext.Attached, 1.0), across));
                }
            }
        }

        /// <summary>Moves the MTEXT by a transformation, as <see cref="TransformEntity"/> says, the turn-over of a mirror already put in it.</summary>
        private void Move(GeoTransform3 transform, GeoTransform3 linkedTransform)
        {
            // An MTEXT has no lean: a transformation that leans its frame is refused, before anything is written, as a circle
            // refuses one that makes it an ellipse.
            GeoVector3 frame = HasDirection() ? Point(11, Origin).ToVector() : OwnDirection;

            if (DxfOcsTransform.Shears(transform, Normal, frame))
            {
                throw new ArgumentException(
                    "The transformation shears the MTEXT, which cannot lean: its direction and its upright would no longer be square.",
                    nameof(transform)
                );
            }

            // A copy holds the words of its column MTEXTs before it is moved, as it is not moved with them; an MTEXT of a
            // drawing moves them with it.
            Unlink();
            List<DxfMText> linked = ColumnTexts();
            GeoVector3 normal = Normal;
            var ocs = new DxfOcsTransform(normal, transform);
            GeoVector3 oldDirection = HasDirection() ? Point(11, Origin).ToVector() : OwnDirection;
            GeoVector3 newDirection = transform.Transform(oldDirection);
            GeoVector3 upright = DxfOcsTransform.Cross(normal, oldDirection);
            double oldHeight = Number(40, 2.5);
            GeoVector3 newUpright = transform.Transform(upright.Multiply(oldHeight / upright.Length));
            double newHeight = newUpright.Length * Math.Sin(Between(newDirection, newUpright));

            if (
                !ocs.NewExtrusion.IsValid
                || !(newHeight > 0.0)
                || !Guard.IsFinite(newHeight)
                || !(newDirection.Length > 0.0)
            )
            {
                throw new ArgumentException("The transformation flattens the MTEXT.", nameof(transform));
            }

            // Turned or mirrored, not scaled, its height and width are left as they are, as AutoCAD 2021 leaves them, rather than
            // written 2.500000000000001 of 2.5.
            bool unscaled =
                ocs.ScaleUniform
                && Math.Abs(transform.Transform(oldDirection.Divide(oldDirection.Length)).Length - 1.0) <= 1E-12;

            if (unscaled)
            {
                newHeight = oldHeight;
            }

            var groups = new List<KeyValuePair<int, string>>();

            if (!Same(newHeight, oldHeight))
            {
                groups.Add(new KeyValuePair<int, string>(40, Numbers.Exact(newHeight + 0.0)));
            }

            if (Value(41) != null)
            {
                double width = unscaled
                    ? WrapWidth
                    : transform.Transform(oldDirection.Multiply(WrapWidth / oldDirection.Length)).Length;

                if (!Same(width, WrapWidth))
                {
                    groups.Add(new KeyValuePair<int, string>(41, Numbers.Exact(width + 0.0)));
                }
            }

            groups.AddRange(PointChanges(10, transform.Transform(Point(10, Origin)), Origin));
            // A direction along the world's x axis is left out, as AutoCAD 2021 leaves it out, whether the record gave one or not
            // and on whatever normal: an MTEXT along x mirrored across a level line, of normal (0, 0, -1), is written with no
            // direction (check mirror-3 GHM3B). One in a plane tilted about y, whose x axis put into the plane reads as it does,
            // is written all the same (an MTEXT along x turned 25 degrees about y reads along (0.906, 0, -0.423), check mirror-9).
            GeoVector3 unitDirection = newDirection.Divide(newDirection.Length);
            bool alongX =
                Math.Abs(unitDirection.X - 1.0) <= 1E-12
                && Math.Abs(unitDirection.Y) <= 1E-12
                && Math.Abs(unitDirection.Z) <= 1E-12;

            if (!alongX)
            {
                // Scaled, the direction is still of unit length, as AutoCAD 2021 writes it: (0.825, 0.565) scaled by 2 stays so.
                GeoVector3 written = unscaled ? newDirection : unitDirection;
                groups.AddRange(PointChanges(11, new GeoPoint3(written.X, written.Y, written.Z), Origin));
            }
            else if (HasDirection())
            {
                groups.Add(new KeyValuePair<int, string>(11, null));
                groups.Add(new KeyValuePair<int, string>(21, null));
                groups.Add(new KeyValuePair<int, string>(31, null));
            }

            if (Value(50) != null)
            {
                groups.Add(new KeyValuePair<int, string>(50, null));
            }

            groups.AddRange(NormalChanges(ocs.NewExtrusion));

            // Columns are stretched as ezdxf stretches them: their widths along the direction, their heights along the upright.
            ColumnSet columns = RecordColumns();
            double across = transform.Transform(oldDirection.Divide(oldDirection.Length)).Length;
            double up = transform.Transform(upright.Divide(upright.Length)).Length;
            bool inColumns = columns.Type != DxfColumnType.NoColumns && (columns.Embedded || columns.InXData);

            // The box (46) is stretched with its upright, in columns or not, as AutoCAD 2021 scales it (check D35c).
            if (Value(46) != null && !Same(OwnHeight * up, OwnHeight))
            {
                groups.Add(new KeyValuePair<int, string>(46, Numbers.Exact(OwnHeight * up + 0.0)));
            }

            // The contexts are worked out from the record as it is, and written after it.
            List<KeyValuePair<ContextGroups, double[]>> contexts = MTextContext.Moved(
                Shown(out _)?.All,
                false,
                transform,
                normal
            );
            string contents = Written;
            string scaled =
                Math.Abs(oldHeight) > 1E-12 && !Close(oldHeight, newHeight)
                    ? ScaledHeights(contents, newHeight / oldHeight)
                    : contents;
            Set(groups.ToArray());
            SetWritten(scaled);
            WriteMoved(contexts);
            StretchContextColumns(across, up);

            if (inColumns)
            {
                columns.Width *= across;
                columns.Gutter *= across;
                columns.Defined = columns.Defined * up;

                for (int i = 0; i < columns.Heights.Count; i++)
                {
                    columns.Heights[i] *= up;
                }

                WriteRecordColumns(columns, columns.Embedded);
                HeightToColumns();
            }

            foreach (DxfMText column in linked)
            {
                column.TransformBy(linkedTransform);
            }

            if (linked.Count > 0)
            {
                HeightToColumns();
            }
        }

        /// <summary>
        /// Erases the MTEXT, as AutoCAD's <c>Erase</c> does, as <see cref="DxfEntity.Erase"/> says; an MTEXT whose later
        /// columns are MTEXTs of their own (<c>ACAD_MTEXT_COLUMNS</c>, before R2018) takes them with it, as AutoCAD erases one
        /// text.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the MTEXT is in no file, or is erased already.</exception>
        public override void Erase()
        {
            List<DxfMText> linked = ColumnTexts();
            base.Erase();

            foreach (DxfMText column in linked)
            {
                column.Erase();
            }
        }

        /// <summary>
        /// The column MTEXTs the MTEXT links to (<c>ACAD_MTEXT_COLUMNS</c>), in the order it names them: those of its block
        /// with those handles, not erased; none for an MTEXT in no drawing, or one that links to none.
        /// </summary>
        private List<DxfMText> ColumnTexts()
        {
            var found = new List<DxfMText>();
            IReadOnlyList<string> handles = IsResident && !IsErased ? LinkedColumns() : new string[0];

            if (handles.Count == 0 || !(Owner is DxfBlockTableRecord block))
            {
                return found;
            }

            var columns = new Dictionary<string, DxfMText>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfMText mtext in block.AllEntities().OfType<DxfMText>())
            {
                if (mtext != this && mtext.Handle != null && !columns.ContainsKey(mtext.Handle))
                {
                    columns.Add(mtext.Handle, mtext);
                }
            }

            foreach (string handle in handles)
            {
                if (columns.TryGetValue(handle, out DxfMText column) && !found.Contains(column))
                {
                    found.Add(column);
                }
            }

            return found;
        }

        /// <summary>
        /// Makes a change to the MTEXT's place, direction or normal, and moves its column MTEXTs by the same change of its
        /// system, its location, direction and normal taken as an origin and axes; nothing more where the change leaves them
        /// as they were, to the bit.
        /// </summary>
        private void Carried(Action change)
        {
            List<DxfMText> linked = ColumnTexts();

            if (linked.Count == 0)
            {
                change();
                return;
            }

            GeoPoint3 location = Location;
            GeoVector3 direction = Direction;
            GeoVector3 normal = Normal;
            GeoTransform3 before = Frame();
            change();
            GeoPoint3 newLocation = Location;
            GeoVector3 newDirection = Direction;
            GeoVector3 newNormal = Normal;

            if (
                Same(location.X, newLocation.X)
                && Same(location.Y, newLocation.Y)
                && Same(location.Z, newLocation.Z)
                && Same(direction.X, newDirection.X)
                && Same(direction.Y, newDirection.Y)
                && Same(direction.Z, newDirection.Z)
                && Same(normal.X, newNormal.X)
                && Same(normal.Y, newNormal.Y)
                && Same(normal.Z, newNormal.Z)
            )
            {
                return;
            }

            if (!before.TryGetInverse(out GeoTransform3 undo, Tolerance.Default))
            {
                return;
            }

            GeoTransform3 move = Frame().Multiply(undo);

            foreach (DxfMText column in linked)
            {
                column.TransformBy(move);
            }
        }

        /// <summary>The system of the MTEXT: its location the origin, its direction x, its normal z.</summary>
        private GeoTransform3 Frame()
        {
            GeoVector3 z = Normal;
            GeoVector3 x = ReadingDirection;
            GeoVector3 y = DxfOcsTransform.Cross(z, x);
            GeoPoint3 o = Location;
            return new GeoTransform3(
                new double[,]
                {
                    { x.X, y.X, z.X, o.X },
                    { x.Y, y.Y, z.Y, o.Y },
                    { x.Z, y.Z, z.Z, o.Z },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
        }

        /// <summary>
        /// Gives the column MTEXTs their heights, as AutoCAD 2021 writes them: for columns of one height, the MTEXT's height in
        /// their own <c>ACAD_MTEXT_DEFINED_HEIGHT</c>, and in their group 46 where the MTEXT has one; for columns of their own
        /// heights, each its column's in its <c>ACAD_MTEXT_DEFINED_HEIGHT</c>, the second column the second height; a height of
        /// nought written as none, the block taken out. Nothing where they are as that already.
        /// </summary>
        private void HeightToColumns()
        {
            List<DxfMText> linked = ColumnTexts();
            ColumnSet columns = linked.Count == 0 ? null : Columns();

            if (columns == null || columns.Type == DxfColumnType.NoColumns)
            {
                return;
            }

            bool manual = columns.Type == DxfColumnType.DynamicColumns && !columns.Auto;
            bool group = !manual && Value(46) != null;

            for (int k = 0; k < linked.Count; k++)
            {
                DxfMText column = linked[k];
                double height = manual ? (k + 1 < columns.Heights.Count ? columns.Heights[k + 1] : 0.0) : OwnHeight;

                if (group && !Same(column.Number(46, double.NaN), height))
                {
                    column.Set(new KeyValuePair<int, string>(46, Numbers.Exact(height + 0.0)));
                }

                List<DxfTypedValue> data = (column.GetXDataForApplication("ACAD") ?? new DxfTypedValue[0])
                    .Skip(1)
                    .ToList();
                int at = Find(data, "ACAD_MTEXT_DEFINED_HEIGHT");
                int end = at < 0 ? -1 : End(data, at);

                if (!(height > 0.0))
                {
                    if (Cut(data, "ACAD_MTEXT_DEFINED_HEIGHT") >= 0)
                    {
                        column.WriteXData(new[] { new DxfTypedValue(1001, "ACAD") }.Concat(data).ToList(), false);
                    }

                    continue;
                }

                bool same =
                    at >= 0
                    && data.GetRange(at, end - at + 1)
                        .Any(g => g.TypeCode == 1040 && Numbers.TryRead(g.Value, out double now) && Same(now, height));

                if (same)
                {
                    continue;
                }

                var block = new[]
                {
                    new DxfTypedValue(1000, "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"),
                    new DxfTypedValue(1070, "46"),
                    new DxfTypedValue(1040, Numbers.Exact(height + 0.0)),
                    new DxfTypedValue(1000, "ACAD_MTEXT_DEFINED_HEIGHT_END"),
                };

                if (at >= 0)
                {
                    data.RemoveRange(at, end - at + 1);
                }

                data.InsertRange(at >= 0 ? at : data.Count, block);
                column.WriteXData(new[] { new DxfTypedValue(1001, "ACAD") }.Concat(data).ToList(), false);
            }
        }

        /// <summary>
        /// Refuses a text style the file of the block has not, unless the MTEXT is a copy of another drawing that has it, which
        /// is copied with it, as a <see cref="DxfDBText"/> refuses one. Writes the columns of an MTEXT made in code, or copied
        /// from another drawing, in the form of the drawing it is added to: from R2018 in its embedded object, before it in the
        /// extended data of ACAD, as <see cref="ColumnType"/> says; a copy of one whose later columns are MTEXTs of their own
        /// holding their words itself first (<see cref="Unlink"/>).
        /// </summary>
        internal override void Appending(DxfBlockTableRecord owner)
        {
            CheckTextStyle(owner.File, Item.File.Origin, Value(7), "entity");

            if ((Fill() & 16) != 0 && owner.File != null && owner.File.Supports(1032))
            {
                NameMaintenance(owner.File.Database);
            }

            // A drawing of R2000 opened from a DWG holds a mask as R2004 does, in groups the trimming takes out: it goes through
            // the data R2000 keeps it in.
            bool ofR2000 = owner.File != null && owner.File.TakesTrueColours && !owner.File.Supports(1018);
            TakeForm(owner.File, true, ofR2000 ? 1015 : 0);
            Unlink();
            ColumnSet columns = RecordColumns();

            if (
                owner.File != null
                && columns.Type != DxfColumnType.NoColumns
                && owner.File.Supports(1032) != columns.Embedded
            )
            {
                bool embedded = owner.File.Supports(1032);
                WriteRecordColumns(columns, embedded);
                HeightToColumns();
                WrapWidth = Span(columns, embedded);
            }

            TrimToVersion(owner.File);

            if (ofR2000)
            {
                TakeForm(owner.File, false);
            }
        }

        /// <summary>
        /// Gives an MTEXT going into a drawing, made in code or copied from one of any version, its frame and mask in the form of
        /// that drawing (<see cref="DxfVersionConverter.FillForm"/>). <paramref name="forget"/> for a copy whose extended data
        /// still name the original's border polyline, which is the original's to lose; not for one in a block brought, whose
        /// handles are translated already. <paramref name="version"/> is the version of the form where it is not the file's.
        /// </summary>
        internal void TakeForm(DxfFile file, bool forget, int version = 0)
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();

            if (
                file == null
                || !file.HasMarkers
                || ((Fill() & 17) == 0 && Find(data, TextBorders) < 0 && !data.Any(IsBackgroundData))
            )
            {
                return;
            }

            // The polyline stays with the original: AutoCAD 2021 draws no frame for one naming handle 0, so the naming goes.
            bool forgot = forget && TakeOutBorderHandle(data);

            var mine = new List<DxfTypedValue> { new DxfTypedValue(100, "AcDbMText") };
            mine.AddRange(OwnOf(this));
            mine.AddRange(data);
            List<DxfTypedValue> made = DxfVersionConverter.FillForm(
                mine,
                version > 0 ? version
                    : file.TakesTrueColours ? Math.Max(1018, DxfVersions.Number(file.Version))
                    : DxfVersions.Number(file.Version)
            );
            var changed = new List<KeyValuePair<int, string>>();

            foreach (int code in new[] { 90, 63, 421, 431, 45, 441 })
            {
                string value = made.TakeWhile(g => g.TypeCode != 1001 && g.TypeCode != 101)
                    .Where(g => g.TypeCode == code)
                    .Select(g => g.Value)
                    .FirstOrDefault();

                if (!string.Equals(value?.Trim(), Value(code)?.Trim(), StringComparison.Ordinal))
                {
                    changed.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            if (changed.Count > 0)
            {
                Set(changed.ToArray());
            }

            List<DxfTypedValue> now = made.SkipWhile(g => g.TypeCode != 1001).ToList();

            if (
                forgot
                || now.Count != data.Count
                || now.Where((g, i) => g.TypeCode != data[i].TypeCode || g.Value != data[i].Value).Any()
            )
            {
                WriteXData(now.Count > 0 ? now : new List<DxfTypedValue> { new DxfTypedValue(1001, "ACAD") }, false);
            }
        }

        private static bool IsBackgroundData(DxfTypedValue group) =>
            group.TypeCode == 1000 && group.Value.Trim() == "ACAD_MTEXT_BBRT";

        /// <summary>
        /// The TEXTs the MTEXT is written as in a drawing of R12 (<paramref name="target"/>), which has no MTEXT, each in no file
        /// with the MTEXT's look: one for each paragraph (<c>\P</c>, a column break <c>\N</c> taken as one), not wrapped at its
        /// width, which takes the letters of its font; its words without their formatting as <see cref="Text"/> reads them, a
        /// height of a code in the words left out; <see cref="TextHeight"/> high, along its
        /// <see cref="Direction"/> in the plane of its <see cref="Normal"/>, the lines <see cref="LineSpaceDistance"/> apart, the
        /// whole of them standing where its <see cref="Attachment"/> holds them, and each held at the left, the middle or the right
        /// of its baseline as the MTEXT is held; in its text style where that drawing has it, else in Standard (in its own, with
        /// no drawing given). A line with no words is left out, its place kept. Where the MTEXT's fonts measure its words, its
        /// lines and their runs as <see cref="Explode"/> says (check F4), and a stack as <see cref="DxfStackShape"/> lays it out:
        /// the TEXT of its numerator, its LINE where it has a bar or a slash, the TEXT of its denominator.
        /// </summary>
        /// <param name="target">The drawing of R12 the TEXTs go to, or none.</param>
        /// <param name="strikes">
        /// Not null where the MTEXT is saved as R12: the letters struck through (<c>\K</c>) are then no <c>%%K</c> in the TEXTs, and
        /// the LINEs AutoCAD 2021 draws through them, which it keeps outside the block of the TEXTs, are added to it. The TEXT of a run
        /// that a colour code gave a colour (<c>\C3;</c>, <c>\c255;</c>) then has the colour index nearest it as its group 62, as have the
        /// LINEs of its stack's bar and of the letters struck through.
        /// </param>
        internal List<DxfEntity> R12Texts(DxfFile target, List<DxfEntity> strikes = null)
        {
            // Saved as R12, the colour a run is given by a code (\C, \c) is the colour index of its TEXT and of the LINEs drawn with it.
            DxfEntity Tinted(DxfEntity piece, int color)
            {
                if (strikes != null && color >= 0 && color < 256)
                {
                    piece.ColorIndex = color;
                }

                return piece;
            }

            // A line through struck letters is of the colour of the run it begins in.
            int StrikeColor(DxfMTextLayout.Line placed, DxfMTextLayout.Strike strike)
            {
                int color = -1;

                foreach (DxfMTextLayout.Run run in placed.Runs)
                {
                    if (run.Pen <= strike.Pen + 1E-9)
                    {
                        color = run.Color;
                    }
                }

                return color;
            }

            DxfMTextLayout layout = Layout(true, strikes != null);
            List<string> lines = layout == null ? Paragraphs() : null;
            int count = layout == null ? lines.Count : layout.Lines.Count;
            double height = TextHeight;
            double pitch = LineSpaceDistance;
            GeoVector3 normal = Normal;
            GeoVector3 along = ReadingDirection;
            GeoVector3 up = DxfOcsTransform.Normalized(normal.CrossProduct(along));
            int attachment = (int)Attachment;
            attachment = attachment >= 1 && attachment <= 9 ? attachment - 1 : 0;
            int row = attachment / 3;
            int column = attachment % 3;
            double first =
                row == 0 ? -height
                : row == 1 ? (height + (count - 1) * pitch) / 2.0 - height
                : (count - 1) * pitch;
            double top =
                layout == null ? 0.0
                : row == 0 ? 0.0
                : row == 1 ? layout.ActualHeight / 2.0
                : layout.ActualHeight;
            string style = Value(7);
            DxfFile source = IsResident ? Item.File : Item.File.Origin;

            // The style is kept where the drawing has it, or is given it by the copying, by name; else Standard.
            style =
                style != null
                && (
                    target == null
                    || target
                        .TableItems("STYLE")
                        .Exists(s =>
                            string.Equals(
                                DxfReader.NameOf(s.File.ValueOf(s, 2) ?? string.Empty),
                                DxfReader.NameOf(style),
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                    || target.CopiesRecordFrom(source, "STYLE", style)
                )
                    ? style
                    : null;
            double degrees = DxfOcsTransform.Degrees(Rotation);
            GeoPoint3 location = Location;
            var texts = new List<DxfEntity>();

            // A TEXT of the MTEXT's look: the words at a place of its plane, so high, at a width factor, held at the left
            // of its baseline or, as an MTEXT with no fonts is written, at the column it is held at.
            DxfEntity TextAt(
                GeoPoint3 at,
                double size,
                string words,
                double stretch,
                bool held,
                int color = -1,
                double slant = 0.0
            )
            {
                var own = new List<KeyValuePair<int, string>>
                {
                    G(100, "AcDbText"),
                    G(10, Numbers.Exact(at.X + 0.0)),
                    G(20, Numbers.Exact(at.Y + 0.0)),
                    G(30, Numbers.Exact(at.Z + 0.0)),
                    G(40, Numbers.Exact(size + 0.0)),
                    G(1, words),
                    G(50, Numbers.Exact(degrees + 0.0)),
                };

                if (stretch != 1.0)
                {
                    own.Add(G(41, Numbers.Exact(stretch + 0.0)));
                }

                if (slant != 0.0)
                {
                    own.Add(G(51, Numbers.Exact(DxfOcsTransform.Degrees(Math.Atan(slant)) + 0.0)));
                }

                if (style != null)
                {
                    own.Add(G(7, style));
                }

                if (held)
                {
                    own.Add(G(72, column.ToString(CultureInfo.InvariantCulture)));
                    own.Add(G(11, Numbers.Exact(at.X + 0.0)));
                    own.Add(G(21, Numbers.Exact(at.Y + 0.0)));
                    own.Add(G(31, Numbers.Exact(at.Z + 0.0)));
                }

                own.Add(G(210, Numbers.Exact(normal.X + 0.0)));
                own.Add(G(220, Numbers.Exact(normal.Y + 0.0)));
                own.Add(G(230, Numbers.Exact(normal.Z + 0.0)));
                own.Add(G(100, "AcDbText"));
                return Tinted(Of(Item.File.TextOf(Item, own)), color);
            }

            // A point of the plane of the MTEXT, so far along its direction and so far up from where it is held.
            GeoPoint3 Along(double across, double rise) =>
                new GeoPoint3(
                    location.X + (along.X * across) + (up.X * rise),
                    location.Y + (along.Y * across) + (up.Y * rise),
                    location.Z + (along.Z * across) + (up.Z * rise)
                );

            for (int k = 0, part = 0; k < count; part++)
            {
                // Each line of a layout breaks into its runs of one look, a TEXT each (check F4).
                DxfMTextLayout.Run run =
                    layout == null ? null
                    : layout.Lines[k].Runs.Count == 0 ? null
                    : layout.Lines[k].Runs[part];
                string words = layout == null ? lines[k] : run?.Words ?? string.Empty;
                int line = k;

                if (layout == null || part + 1 >= layout.Lines[k].Runs.Count)
                {
                    k++;
                    part = -1;
                }

                // A stack is the TEXT of its numerator, its LINE where it has one, and the TEXT of its denominator, even of no
                // words, each at the place its shape gives from where the pen stands.
                if (run?.Stack != null)
                {
                    DxfStackShape stack = run.Stack;
                    DxfMTextLayout.Line placed = layout.Lines[line];
                    double rise = top + placed.Baseline + run.Rise;
                    double across = (-column * placed.Measure.ActualWidth / 2.0) - placed.Start + run.Pen;
                    texts.Add(
                        TextAt(
                            WorldToOcs(normal, Along(across + stack.NumeratorX, rise + stack.NumeratorY)),
                            run.Height,
                            stack.Prefix + stack.Numerator,
                            run.Width,
                            false,
                            run.Color
                        )
                    );

                    if (stack.HasLine)
                    {
                        GeoPoint3 from = Along(across + stack.LineX0, rise + stack.LineY0);
                        GeoPoint3 to = Along(across + stack.LineX1, rise + stack.LineY1);
                        var bar = new List<KeyValuePair<int, string>>
                        {
                            G(100, "AcDbLine"),
                            G(10, Numbers.Exact(from.X + 0.0)),
                            G(20, Numbers.Exact(from.Y + 0.0)),
                            G(30, Numbers.Exact(from.Z + 0.0)),
                            G(11, Numbers.Exact(to.X + 0.0)),
                            G(21, Numbers.Exact(to.Y + 0.0)),
                            G(31, Numbers.Exact(to.Z + 0.0)),
                        };
                        texts.Add(Tinted(Of(Item.File.TextOf(Item, bar, "LINE")), run.Color));
                    }

                    texts.Add(
                        TextAt(
                            WorldToOcs(normal, Along(across + stack.DenominatorX, rise)),
                            run.Height,
                            stack.Prefix + stack.Denominator,
                            run.Width,
                            false,
                            run.Color
                        )
                    );
                    continue;
                }

                // A run of spaces between runs of words is a TEXT of its own, as AutoCAD 2021 explodes one (check F4).
                if (layout == null ? words.Trim().Length == 0 : words.Length == 0)
                {
                    continue;
                }

                GeoPoint3 at;

                if (layout == null)
                {
                    double rise = first - line * pitch;
                    at = WorldToOcs(
                        normal,
                        new GeoPoint3(location.X + up.X * rise, location.Y + up.Y * rise, location.Z + up.Z * rise)
                    );
                }
                else
                {
                    // Each line held at its left where the font puts it, its ink at the left of its place in the box (check F4).
                    DxfTextLine measure = layout.Lines[line].Measure;
                    double rise = top + layout.Lines[line].Baseline + run.Rise;
                    double across = (-column * measure.ActualWidth / 2.0) - layout.Lines[line].Start + run.Pen;
                    at = WorldToOcs(
                        normal,
                        new GeoPoint3(
                            location.X + (along.X * across) + (up.X * rise),
                            location.Y + (along.Y * across) + (up.Y * rise),
                            location.Z + (along.Z * across) + (up.Z * rise)
                        )
                    );
                }

                texts.Add(
                    TextAt(
                        at,
                        run == null ? height : run.Height,
                        words,
                        run == null ? 1.0 : run.Width,
                        column != 0 && layout == null,
                        run == null ? -1 : run.Color,
                        run == null ? 0.0 : run.Slant
                    )
                );
            }

            // The lines through struck letters, each of the linetype CONTINUOUS, as AutoCAD 2021 draws them; they stand outside
            // the block of the TEXTs, so they are given apart.
            if (strikes != null && layout != null)
            {
                foreach (DxfMTextLayout.Line placed in layout.Lines)
                {
                    foreach (DxfMTextLayout.Strike strike in placed.Strikes)
                    {
                        double rise = top + placed.Baseline + strike.Rise;
                        double across = (-column * placed.Measure.ActualWidth / 2.0) - placed.Start + strike.Pen;
                        GeoPoint3 from = Along(across, rise);
                        GeoPoint3 to = Along(across + strike.Length, rise);
                        var through = new List<KeyValuePair<int, string>>
                        {
                            G(100, "AcDbLine"),
                            G(10, Numbers.Exact(from.X + 0.0)),
                            G(20, Numbers.Exact(from.Y + 0.0)),
                            G(30, Numbers.Exact(from.Z + 0.0)),
                            G(11, Numbers.Exact(to.X + 0.0)),
                            G(21, Numbers.Exact(to.Y + 0.0)),
                            G(31, Numbers.Exact(to.Z + 0.0)),
                        };
                        DxfEntity line = Of(Item.File.TextOf(Item, through, "LINE"));
                        Tinted(line, StrikeColor(placed, strike));
                        line.Linetype = "CONTINUOUS";
                        strikes.Add(line);
                    }
                }
            }

            return texts;
        }

        /// <summary>
        /// The five corners, in the world, of the frame AutoCAD draws round the words of a multileader: the box that holds the
        /// ink of every line as the font lays it out, with <paramref name="gap"/> on each side, from the top left round to the
        /// top left again. "Note" of txt 2.5 high, held at the middle left at (30, 20), has its ink from (30, 18.66) to (39.17,
        /// 21.16), so a gap of 0.09 gives the corners (29.91, 21.25), (39.26, 21.25), (39.26, 18.57) and (29.91, 18.57).
        /// </summary>
        /// <param name="gap">How far the frame stands off the ink.</param>
        /// <returns>
        /// The corners; null where the words leave no ink, or are not measured: with no fonts; where the style's font is not
        /// found, is a shape font that is no unifont, or the style has a width factor other than 1 or an oblique angle; for
        /// words in columns; for a stack, an inline font, <c>\\Q</c>, <c>\\p</c> or another code but <c>\\P</c>, <c>\\~</c>, <c>\\W</c>,
        /// <c>\\H</c>, <c>\\T</c>, <c>\\A</c>, <c>\\C</c>, <c>\\c</c>, <c>\\L</c>, <c>\\O</c> and <c>\\K</c>; and in a TrueType font for
        /// <c>\\T</c>, and for <c>\\W</c>, <c>\\H</c> or the braces of a group after a letter.
        /// </returns>
        internal List<GeoPoint3> InkFrame(double gap)
        {
            DxfMTextLayout layout = Layout();

            if (layout == null)
            {
                return null;
            }

            int attachment = (int)Attachment;
            attachment = attachment >= 1 && attachment <= 9 ? attachment - 1 : 0;
            int row = attachment / 3;
            int column = attachment % 3;
            double top =
                row == 0 ? 0.0
                : row == 1 ? layout.ActualHeight / 2.0
                : layout.ActualHeight;
            double left = double.PositiveInfinity;
            double right = double.NegativeInfinity;
            double bottom = double.PositiveInfinity;
            double high = double.NegativeInfinity;

            foreach (DxfMTextLayout.Line line in layout.Lines)
            {
                DxfTextLine measure = line.Measure;

                if (!measure.HasInk)
                {
                    continue;
                }

                double start = -column * measure.ActualWidth / 2.0;
                left = Math.Min(left, start);
                right = Math.Max(right, start + measure.InkRight - measure.InkLeft);
                bottom = Math.Min(bottom, top + line.Baseline + measure.InkBottom);
                high = Math.Max(high, top + line.Baseline + measure.InkTop);
            }

            if (double.IsInfinity(left))
            {
                return null;
            }

            GeoVector3 along = ReadingDirection;
            GeoVector3 up = DxfOcsTransform.Normalized(Normal.CrossProduct(along));
            GeoPoint3 location = Location;
            GeoPoint3 Corner(double x, double y) =>
                new GeoPoint3(
                    location.X + along.X * x + up.X * y,
                    location.Y + along.Y * x + up.Y * y,
                    location.Z + along.Z * x + up.Z * y
                );
            return new List<GeoPoint3>
            {
                Corner(left - gap, high + gap),
                Corner(right + gap, high + gap),
                Corner(right + gap, bottom - gap),
                Corner(left - gap, bottom - gap),
                Corner(left - gap, high + gap),
            };
        }

        /// <summary>
        /// The TEXT AutoCAD writes into an R12 for the words of an angular dimension, whose block it draws as an R12 would: one
        /// TEXT of the words, held at the left of its baseline (<c>72</c> and <c>71</c> of nought), not laid out by the fonts but
        /// put 2 heights before and 1.77 heights below the place the MTEXT is held at, however long the words, with a degree sign
        /// written <c>%%d</c>. "90" and a degree sign 0.18 high held at (30, 30) give "90%%d" at (29.64, 29.6814).
        /// </summary>
        /// <returns>The TEXT, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        internal DxfEntity R12AngularText()
        {
            double height = TextHeight;
            GeoVector3 normal = Normal;
            GeoVector3 along = ReadingDirection;
            GeoVector3 up = DxfOcsTransform.Normalized(normal.CrossProduct(along));
            GeoPoint3 location = Location;
            GeoPoint3 at = WorldToOcs(
                normal,
                new GeoPoint3(
                    location.X - along.X * 2.0 * height - up.X * 1.77 * height,
                    location.Y - along.Y * 2.0 * height - up.Y * 1.77 * height,
                    location.Z - along.Z * 2.0 * height - up.Z * 1.77 * height
                )
            );
            string words = Text.Replace("°", "%%d").Replace("±", "%%p").Replace("∅", "%%c");
            var own = new List<KeyValuePair<int, string>>
            {
                G(100, "AcDbText"),
                G(10, Numbers.Exact(at.X + 0.0)),
                G(20, Numbers.Exact(at.Y + 0.0)),
                G(30, Numbers.Exact(at.Z + 0.0)),
                G(40, Numbers.Exact(height + 0.0)),
                G(1, words),
                G(210, Numbers.Exact(normal.X + 0.0)),
                G(220, Numbers.Exact(normal.Y + 0.0)),
                G(230, Numbers.Exact(normal.Z + 0.0)),
                G(100, "AcDbText"),
            };
            return Of(Item.File.TextOf(Item, own));
        }

        /// <summary>
        /// How far along its direction from its <see cref="Location"/> the ink of the first line of the words begins, as the font
        /// lays them out: the line held at its middle or its right stands that far from the place the words are held at. Words
        /// of 11.67 held at the middle begin 5.83 before it.
        /// </summary>
        /// <returns>The distance; null where no font measures the words, or the first line leaves no ink.</returns>
        internal double? FirstInkOffset()
        {
            DxfMTextLayout layout = Layout();

            if (layout == null || layout.Lines.Count == 0 || !layout.Lines[0].Measure.HasInk)
            {
                return null;
            }

            int attachment = (int)Attachment;
            int column = attachment >= 1 && attachment <= 9 ? (attachment - 1) % 3 : 0;
            return -column * layout.Lines[0].Measure.ActualWidth / 2.0;
        }

        private static KeyValuePair<int, string> G(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        /// <summary>
        /// The paragraphs of the MTEXT's words without their formatting, as <see cref="Text"/> reads them, a column break
        /// (<c>\N</c>) beginning one as a new paragraph (<c>\P</c>) does; blank paragraphs at the end left out, as ezdxf leaves
        /// them out, so that <c>a\P\Pb\P</c> is the three lines a, nothing and b.
        /// </summary>
        private List<string> Paragraphs()
        {
            var record = new DxfReader.Record("MTEXT", 0);
            record.Add(10, "0");
            record.Add(20, "0");
            record.Add(40, "1");

            var joined = new StringBuilder();

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 101)
                {
                    break;
                }

                if (group.TypeCode == 3 || group.TypeCode == 1)
                {
                    joined.Append(group.Value);
                }
            }

            if (joined.Length > 0)
            {
                record.Add(1, ColumnBreaksAsParagraphs(joined.ToString()));
            }

            string text = string.Empty;

            foreach (object shape in DxfReader.ShapesOf(record, Tolerance.Default))
            {
                if (shape is DxfText read)
                {
                    text = read.Value;
                    break;
                }
            }

            var lines = new List<string>(text.Split('\n'));

            while (lines.Count > 1 && lines[lines.Count - 1].Trim().Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return lines;
        }

        /// <summary>Words with each column break (<c>\N</c>) written as a new paragraph (<c>\P</c>), an escaped backslash (<c>\\</c>) kept as it is.</summary>
        private static string ColumnBreaksAsParagraphs(string words)
        {
            var made = new StringBuilder(words.Length);

            for (int i = 0; i < words.Length; i++)
            {
                if (words[i] == '\\' && i + 1 < words.Length && (words[i + 1] == '\\' || words[i + 1] == 'N'))
                {
                    made.Append(words[i + 1] == 'N' ? "\\P" : "\\\\");
                    i++;
                    continue;
                }

                made.Append(words[i]);
            }

            return made.ToString();
        }

        /// <summary>
        /// Gets the texts the MTEXT breaks into, as AutoCAD's <c>Explode</c> does: one TEXT for each paragraph (<c>\P</c>, a column
        /// break <c>\N</c> taken as one), its formatting and the heights of its codes left out as <see cref="Text"/> leaves them
        /// out, as an MTEXT is written into a drawing of R12 (see <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>): each
        /// in its text style, its height, turn and plane, the lines spaced as <see cref="LineSpaceDistance"/> says. B-12 and M16
        /// on two lines, 2.5 high, held at the top left at (10, 20), come out as two TEXTs on the baselines 17.5 and 13.33 high.
        /// Where the drawing's <see cref="DxfDatabase.FontSearchPath"/> measures its words (<see cref="ActualWidth"/>), as AutoCAD
        /// 2021 explodes it (check F4): a TEXT for each run of letters of one look of each line as the font lays them out, wrapped
        /// at its <see cref="Width"/>, held at its left where the pen stands at the run, the ink of the line at the left of its
        /// place in the box (or centred on, or ending at, the <see cref="Location"/> for an MTEXT held at its centre or right),
        /// each its height and width factor, a line under, over or through it written <c>%%U</c>, <c>%%O</c> or <c>%%K</c>:
        /// "A\H2x;B\H0.5x;C\PDEF" of txt.shx 4 high held at the top left at (10, 20) comes out as A at (10, 12), B 8 high at
        /// (14, 12), C at (22, 12) and DEF at (10, 4). A colour within the words is not given to its TEXT. A stack (the
        /// words <c>1</c> over <c>2</c> in <c>A\S1/2;B</c>) is the TEXT of its numerator, a LINE for its bar or slash, and the TEXT
        /// of its denominator, each as high as the letters of the stack, where the fonts measure the words (see
        /// <see cref="DxfStackShape"/>): txt.shx 0.18 high held at the top left at (10, 10) gives A at (10, 9.58), the 1 at (10.21,
        /// 9.82), the bar from (10.18, 9.79) to (10.3, 9.79), the 2 at (10.18, 9.58) and B at (10.36, 9.58); a stack with a line
        /// under, over or through it, or in a TrueType font, is left as the TEXT of its words.
        /// </summary>
        /// <returns>The <see cref="DxfDBText"/> objects, in no file, to be added to a drawing by
        /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        public override IReadOnlyList<DxfEntity> Explode() => R12Texts(null).AsReadOnly();

        [DxfType("MTEXT")]
        internal static DxfEntity Create(DxfItem item) => new DxfMText(item);

        /// <summary>
        /// The width factor the words open with, <c>\W2.0000;</c>, as AutoCAD 2021 opens those of an attribute of several lines
        /// whose text is wider or narrower than its style; 1 where they open with none.
        /// </summary>
        internal double OpeningWidthFactor
        {
            get { return OpeningWidthOf(Written, out _); }
        }

        /// <summary>The width factor words open with, and where the words after it begin; 1 and 0 where they open with none.</summary>
        internal static double OpeningWidthOf(string words, out int after)
        {
            int end = words.StartsWith("\\W", StringComparison.Ordinal) ? words.IndexOf(';') : -1;
            double width = 1.0;
            bool opens = end > 0 && Numbers.TryRead(words.Substring(2, end - 2), out width) && width > 0.0;
            after = opens ? end + 1 : 0;
            return opens ? width : 1.0;
        }

        /// <summary>A new MTEXT in no file of the groups an ATTRIB or ATTDEF embeds of one (those after its 101), as AutoCAD's <c>MTextAttribute</c> gives it.</summary>
        internal static DxfMText OfEmbedded(IEnumerable<DxfTypedValue> groups) =>
            new DxfMText(new[] { new DxfTypedValue(100, "AcDbMText") }.Concat(groups));

        /// <summary>A new MTEXT in no file written in one go: the groups of its entity after its layer (its colour), then <c>100 AcDbMText</c> and its own; for the many a table's block is drawn with.</summary>
        internal static DxfMText OfGroups(IEnumerable<DxfTypedValue> groups) => new DxfMText(groups);

        /// <summary>
        /// The handles of the column MTEXTs the MTEXT links to, the 1005s of its <c>ACAD_MTEXT_COLUMNS</c>, as a file before
        /// R2018 writes the columns after its first; empty where it links to none.
        /// </summary>
        private IReadOnlyList<string> LinkedColumns()
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();
            int at = Find(data, "ACAD_MTEXT_COLUMNS");
            return at < 0
                ? new string[0]
                : data.GetRange(at, End(data, at) - at + 1)
                    .Where(g => g.TypeCode == 1005)
                    .Select(g => g.Value.Trim())
                    .ToList();
        }

        /// <summary>
        /// Makes a copy in no file, one of an MTEXT whose later columns are MTEXTs of their own (<c>ACAD_MTEXT_COLUMNS</c>, before
        /// R2018), hold their words itself and link to none of them, so that no two MTEXTs claim the same columns: the words of
        /// each column MTEXT of the drawing it was copied from put after its own, after a column break (<c>\N</c>) for static
        /// columns, run on for dynamic ones; its columns kept. Nothing for an MTEXT of a file, or one that links to none.
        /// </summary>
        internal void Unlink()
        {
            IReadOnlyList<string> handles = Item.File.IsDetached ? LinkedColumns() : new string[0];

            if (handles.Count == 0)
            {
                return;
            }

            var words = new List<string> { Written };
            DxfDatabase origin = Item.File.Origin?.Database;

            if (origin != null)
            {
                var columns = new Dictionary<string, DxfMText>(StringComparer.OrdinalIgnoreCase);

                foreach (DxfBlockTableRecord block in origin.BlockTable)
                {
                    foreach (DxfMText mtext in block.AllEntities().OfType<DxfMText>())
                    {
                        if (mtext.Handle != null && !columns.ContainsKey(mtext.Handle))
                        {
                            columns.Add(mtext.Handle, mtext);
                        }
                    }
                }

                foreach (string handle in handles)
                {
                    if (columns.TryGetValue(handle, out DxfMText column) && !column.IsErased)
                    {
                        words.Add(column.Written);
                    }
                }
            }

            bool breaks = Columns().Type == DxfColumnType.StaticColumns;

            for (int i = 0; breaks && i < words.Count - 1; i++)
            {
                words[i] = words[i].EndsWith("\\N", StringComparison.Ordinal) ? words[i] : words[i] + "\\N";
            }

            List<DxfTypedValue> data = GetXDataForApplication("ACAD").Skip(1).ToList();
            Cut(data, "ACAD_MTEXT_COLUMNS");
            WriteXData(new[] { new DxfTypedValue(1001, "ACAD") }.Concat(data).ToList(), false);
            SetWritten(string.Concat(words));
        }

        /// <summary>The text style of an MTEXT as its group 7 writes it, escapes and all; Standard where it gives none.</summary>
        internal static string StyleOf(DxfMText mtext) => mtext.Value(7) ?? "Standard";

        /// <summary>Gives an MTEXT the text style of a name as a group 7 writes it; nothing where it has it.</summary>
        internal static void SetStyleOf(DxfMText mtext, string style)
        {
            if (!string.Equals(mtext.Value(7) ?? "Standard", style, StringComparison.Ordinal))
            {
                mtext.Set(new KeyValuePair<int, string>(7, style));
            }
        }

        /// <summary>The MTEXT's own groups, after its marker and before an embedded object of its columns (101), as an ATTRIB or ATTDEF embeds them.</summary>
        internal static List<DxfTypedValue> OwnOf(DxfMText mtext) =>
            mtext.GetOwnGroups(0).Skip(1).TakeWhile(g => g.TypeCode != 101).ToList();

        /// <summary>
        /// The groups an ATTRIB or ATTDEF embeds of an MTEXT, after its 101: the MTEXT's own, and those AutoCAD always writes
        /// put in where it has none, as ezdxf puts them: its location, height 2.5, width and box height nought, held at its top
        /// left, flowing by its style, the style Standard, and single spacing at least.
        /// </summary>
        internal static List<DxfTypedValue> EmbeddedOf(DxfMText mtext)
        {
            var mine = new List<DxfTypedValue> { new DxfTypedValue(100, "AcDbMText") };
            mine.AddRange(OwnOf(mtext));
            mine.AddRange(mtext.GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]);
            List<DxfTypedValue> own = DxfVersionConverter
                .FillForm(mine, 1032)
                .Skip(1)
                .TakeWhile(g => g.TypeCode != 1001 && g.TypeCode != 101)
                .ToList();
            var defaults = new[]
            {
                new KeyValuePair<int, string>(10, "0"),
                new KeyValuePair<int, string>(20, "0"),
                new KeyValuePair<int, string>(30, "0"),
                new KeyValuePair<int, string>(40, "2.5"),
                new KeyValuePair<int, string>(41, "0"),
                new KeyValuePair<int, string>(46, "0"),
                new KeyValuePair<int, string>(71, "1"),
                new KeyValuePair<int, string>(72, "5"),
                new KeyValuePair<int, string>(7, "Standard"),
                new KeyValuePair<int, string>(73, "1"),
                new KeyValuePair<int, string>(44, "1"),
            };

            foreach (KeyValuePair<int, string> group in defaults)
            {
                if (own.FindIndex(g => g.TypeCode == group.Key) < 0)
                {
                    Put(own, group);
                }
            }

            return own;
        }

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>The words with every height <c>\H</c> given in drawing units scaled, as ezdxf scales them: to three figures; one against the height (<c>\H1.5x;</c> or <c>\H1.5X;</c>) and escaped <c>\\H</c> kept.</summary>
        internal static string ScaledHeights(string contents, double factor)
        {
            if (contents.IndexOf("\\H", StringComparison.Ordinal) < 0)
            {
                return contents;
            }

            factor = Math.Abs(factor);
            var scaled = new StringBuilder(contents.Length);
            int i = 0;

            while (i < contents.Length)
            {
                if (contents[i] != '\\')
                {
                    scaled.Append(contents[i++]);
                    continue;
                }

                if (i + 1 < contents.Length && contents[i + 1] == '\\')
                {
                    scaled.Append("\\\\");
                    i += 2;
                    continue;
                }

                if (i + 1 < contents.Length && contents[i + 1] == 'H')
                {
                    scaled.Append("\\H");
                    i += 2;
                    int start = i;

                    while (i < contents.Length && ((contents[i] >= '0' && contents[i] <= '9') || contents[i] == '.'))
                    {
                        i++;
                    }

                    // Accept optional scientific exponent (e.g. 1e+03, 2.5E-2) produced by General().
                    if (i > start && i < contents.Length && (contents[i] == 'e' || contents[i] == 'E'))
                    {
                        int exp = i + 1;

                        if (exp < contents.Length && (contents[exp] == '+' || contents[exp] == '-'))
                        {
                            exp++;
                        }

                        int digits = exp;

                        while (exp < contents.Length && contents[exp] >= '0' && contents[exp] <= '9')
                        {
                            exp++;
                        }

                        if (exp > digits)
                        {
                            i = exp;
                        }
                    }

                    if (i < contents.Length && (contents[i] == 'x' || contents[i] == 'X'))
                    {
                        scaled.Append(contents, start, i - start + 1);
                        i++;
                        continue;
                    }

                    if (
                        i > start
                        && Numbers.TryRead(contents.Substring(start, i - start), out double size)
                        && Guard.IsFinite(size * factor)
                        && size * factor > 0.0
                    )
                    {
                        scaled.Append(General(size * factor));
                    }
                    else
                    {
                        scaled.Append(contents, start, i - start);
                    }

                    continue;
                }

                scaled.Append(contents[i++]);
            }

            return scaled.ToString();
        }

        /// <summary>A number to three figures as Python's <c>%.3g</c> writes it.</summary>
        private static string General(double value)
        {
            if (value == 0.0 || !Guard.IsFinite(value))
            {
                return "0";
            }

            string e = value.ToString("E2", CultureInfo.InvariantCulture);
            int exponent = int.Parse(
                e.Substring(e.IndexOf('E') + 1),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture
            );

            if (exponent < -4 || exponent >= 3)
            {
                string mantissa = e.Substring(0, e.IndexOf('E'));
                mantissa = mantissa.IndexOf('.') >= 0 ? mantissa.TrimEnd('0').TrimEnd('.') : mantissa;
                return mantissa
                    + "e"
                    + (exponent < 0 ? "-" : "+")
                    + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
            }

            string fixedPoint = value.ToString(
                "F" + Math.Max(0, 2 - exponent).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture
            );
            return fixedPoint.IndexOf('.') >= 0 ? fixedPoint.TrimEnd('0').TrimEnd('.') : fixedPoint;
        }

        private static double Turn(double angle)
        {
            const double Round = 2.0 * Math.PI;
            double turned = angle % Round;
            turned = turned < 0.0 ? turned + Round : turned;
            return turned >= Round ? turned - Round : turned + 0.0;
        }

        private static double Between(GeoVector3 a, GeoVector3 b)
        {
            double cos = a.DotProduct(b) / (a.Length * b.Length);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos)));
        }

        private static bool Close(double a, double b) =>
            Math.Abs(a - b) <= Math.Max(1E-9 * Math.Max(Math.Abs(a), Math.Abs(b)), 0.0);

        /// <summary>A direction of the world in the system of a normal's plane, as the reader takes one there.</summary>
        private static GeoVector3 Plane(GeoVector3 normal, GeoVector3 direction)
        {
            GeoPoint3 p = WorldToOcs(normal, new GeoPoint3(direction.X, direction.Y, direction.Z));
            return new GeoVector3(p.X, p.Y, p.Z);
        }

        /// <summary>A direction of the system of a normal's plane in the world.</summary>
        private static GeoVector3 World(GeoVector3 normal, GeoVector3 direction)
        {
            GeoPoint3 p = OcsToWorld(normal, new GeoPoint3(direction.X, direction.Y, direction.Z));
            return new GeoVector3(p.X, p.Y, p.Z);
        }

        private bool HasDirection() => Value(11) != null || Value(21) != null || Value(31) != null;

        /// <summary>
        /// Gives a copy that carries contexts, added to a drawing that holds no list of scales, the placing it is read at, as
        /// AutoCAD 2021's copy reads (check D35b): its attachment, location, direction, height, width and box, its contexts left
        /// behind.
        /// </summary>
        private protected override void LeaveContexts()
        {
            if (Shown(out _) == null)
            {
                base.LeaveContexts();
                return;
            }

            DxfAttachmentPoint attachment = Attachment;
            GeoPoint3 location = Location;
            GeoVector3 direction = Direction;
            double textHeight = TextHeight;
            double width = Width;
            double height = Height;
            base.LeaveContexts();
            _contexts = null;
            Attachment = attachment;
            Location = location;
            Direction = direction;
            TextHeight = textHeight;
            Width = width;
            Height = height;
        }

        /// <summary>
        /// The contexts of an annotative MTEXT, as AutoCAD 2021 reads it (<see cref="Location"/>), and the groups of the one it is
        /// shown at, read once until the records of its file next change; null and null for one of none.
        /// </summary>
        private ShownContexts Shown(out ContextGroups shown)
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Tuple<DxfItem, int, ShownContexts, ContextGroups> kept = Volatile.Read(ref _contexts);

            if (kept != null && ReferenceEquals(kept.Item1, item) && kept.Item2 == edits)
            {
                shown = kept.Item4;
                return kept.Item3;
            }

            ShownContexts contexts = ContextsOfType(ContextType, ContextType);
            shown = contexts == null ? null : ContextGroups.Read(contexts.Shown, MTextContext.Codes);
            Volatile.Write(ref _contexts, Tuple.Create(item, edits, contexts, shown));
            return contexts;
        }

        /// <summary>
        /// The text of the first group of a code of the MTEXT itself: in its own part, before an embedded object (group 101),
        /// which repeats the location, direction and sizes for its columns; null where it has none.
        /// </summary>
        private string Value(int code)
        {
            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                if (group.TypeCode == 101)
                {
                    break;
                }

                if (group.TypeCode == code && code != 100)
                {
                    return group.Value;
                }
            }

            return null;
        }

        private double Number(int code, double fallback) =>
            Numbers.TryRead(Value(code), out double value) && Guard.IsFinite(value) ? value : fallback;

        private int WholeNumber(int code, int fallback) =>
            int.TryParse(Value(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

        private bool TryNumber(int code, out double value)
        {
            if (Numbers.TryRead(Value(code), out value) && Guard.IsFinite(value))
            {
                return true;
            }

            value = 0.0;
            return false;
        }

        /// <summary>The point of a code and the two above it, as the reader reads one: a coordinate left out nought, the fallback where all are.</summary>
        private GeoPoint3 Point(int code, GeoPoint3 fallback)
        {
            bool x = TryNumber(code, out double px);
            bool y = TryNumber(code + 10, out double py);
            bool z = TryNumber(code + 20, out double pz);
            return x || y || z ? new GeoPoint3(px, py, pz) : fallback;
        }

        /// <summary>The normal (210, 220, 230) as the reader reads it: of unit length, (0, 0, 1) where the record gives none.</summary>
        private GeoVector3 MNormal()
        {
            bool any = TryNumber(210, out double x) | TryNumber(220, out double y) | TryNumber(230, out double z);
            double length = Math.Sqrt(x * x + y * y + z * z);

            if (!any || !(length > 0.0) || double.IsInfinity(length))
            {
                return new GeoVector3(0.0, 0.0, 1.0);
            }

            return Math.Abs(length - 1.0) <= 1E-12
                ? new GeoVector3(x, y, z)
                : new GeoVector3(x / length, y / length, z / length);
        }

        /// <summary>The groups that set a point: the coordinates that differ from those read, to the bit, and those left out with them.</summary>
        private KeyValuePair<int, string>[] PointChanges(int code, GeoPoint3 value, GeoPoint3 fallback)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }

            GeoPoint3 now = Point(code, fallback);
            return Changes(code, new[] { value.X, value.Y, value.Z }, new[] { now.X, now.Y, now.Z });
        }

        /// <summary>
        /// The groups that set the normal: none where it is the one read, a nought below nought taken as nought; the groups taken
        /// out where it is the drawing's own, (0, 0, 1), as AutoCAD 2021 leaves them out; else each that differs from the
        /// number the record holds.
        /// </summary>
        private KeyValuePair<int, string>[] NormalChanges(GeoVector3 value)
        {
            value = new GeoVector3(value.X + 0.0, value.Y + 0.0, value.Z + 0.0);

            double length = value.Length;

            if (!value.IsValid || !(length > 0.0) || double.IsInfinity(length))
            {
                throw new ArgumentException(
                    "A normal has to be a direction of finite numbers and some length: " + value + " is not.",
                    nameof(value)
                );
            }

            GeoVector3 unit = Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);
            GeoVector3 now = MNormal();

            if (Same(unit.X, now.X) && Same(unit.Y, now.Y) && Same(unit.Z, now.Z))
            {
                return new KeyValuePair<int, string>[0];
            }

            if (unit.X == 0.0 && unit.Y == 0.0 && unit.Z == 1.0)
            {
                return new[]
                {
                    new KeyValuePair<int, string>(210, null),
                    new KeyValuePair<int, string>(220, null),
                    new KeyValuePair<int, string>(230, null),
                };
            }

            TryNumber(210, out double x);
            TryNumber(220, out double y);
            TryNumber(230, out double z);
            return Changes(210, new[] { unit.X, unit.Y, unit.Z }, new[] { x, y, z });
        }

        private KeyValuePair<int, string>[] Changes(int code, double[] values, double[] now)
        {
            var changes = new List<KeyValuePair<int, string>>();
            bool differs = false;

            for (int i = 0; i < values.Length; i++)
            {
                differs |= !Same(values[i], now[i]);
            }

            for (int i = 0; differs && i < values.Length; i++)
            {
                int at = code + 10 * i;

                if (!Same(values[i], now[i]) || Value(at) == null)
                {
                    changes.Add(new KeyValuePair<int, string>(at, Numbers.Exact(values[i] + 0.0)));
                }
            }

            return changes.ToArray();
        }

        private void SetAt(int code, GeoPoint3 value, GeoPoint3 fallback) => Set(PointChanges(code, value, fallback));

        private void SetNumber(int code, double value, double fallback)
        {
            Guard.Finite(value, nameof(value), "The number has to be a finite number.");

            if (!Same(value, Number(code, fallback)))
            {
                Set(new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)));
            }
        }

        private void SetWhole(int code, int value, int fallback)
        {
            if (value != WholeNumber(code, fallback))
            {
                Set(new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture)));
            }
        }

        // Where the groups Set is given wait for one writing of them all; null where each is written as it is given.
        private List<KeyValuePair<int, string>> _gathered;

        /// <summary>
        /// Sets groups of the MTEXT itself, as <see cref="SetOwn"/> does; then, where the MTEXT is in columns, the values its
        /// columns repeat, its attachment, direction, location, width and height in the embedded object or the height in the
        /// extended data, written to agree.
        /// </summary>
        private void Set(params KeyValuePair<int, string>[] groups)
        {
            if (groups.Length == 0)
            {
                return;
            }

            if (_gathered != null)
            {
                _gathered.AddRange(groups);
                return;
            }

            SetOwn(groups);
            ColumnSet columns = RecordColumns();

            if (columns.Type != DxfColumnType.NoColumns && (columns.Embedded || columns.InXData))
            {
                WriteRecordColumns(columns, columns.Embedded);
                HeightToColumns();
            }
        }

        /// <summary>
        /// Sets groups of the MTEXT itself in one writing: as <see cref="DxfEntity"/> sets them, or, where a code the MTEXT
        /// itself lacks is in its embedded object, by writing its own part anew with the embedded object kept as it is.
        /// </summary>
        private void SetOwn(KeyValuePair<int, string>[] groups)
        {
            List<DxfTypedValue> own = new List<DxfTypedValue>(GetOwnGroups(0));
            int embedded = own.FindIndex(g => g.TypeCode == 101);

            if (embedded < 0 || own.Count == 0 || own[0].TypeCode != 100)
            {
                SetGroups(groups);
                return;
            }

            List<DxfTypedValue> head = own.GetRange(1, embedded - 1);
            bool misplaced = false;

            foreach (KeyValuePair<int, string> group in groups)
            {
                bool inHead = head.FindIndex(g => g.TypeCode == group.Key) >= 0;
                bool inEmbedded = own.FindIndex(embedded, g => g.TypeCode == group.Key) >= 0;
                misplaced |= (!inHead && (group.Value != null || inEmbedded)) || (group.Value == null && inEmbedded);
            }

            if (!misplaced)
            {
                SetGroups(groups);
                return;
            }

            foreach (KeyValuePair<int, string> group in groups)
            {
                Put(head, group);
            }

            var codes = new HashSet<int>();
            var run = new List<KeyValuePair<int, string>>();

            for (int i = 1; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);
            }

            foreach (DxfTypedValue group in head)
            {
                run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            for (int i = embedded; i < own.Count; i++)
            {
                run.Add(new KeyValuePair<int, string>(own[i].TypeCode, own[i].Value));
            }

            ReplaceGroups(0, codes, run.ToArray());
        }

        /// <summary>Puts a group in the MTEXT's own part: in the place of the first of its code, or where the order puts it; out where its value is null.</summary>
        private static void Put(List<DxfTypedValue> part, KeyValuePair<int, string> group)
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

            int rank = Rank(group.Key);
            int put = 0;

            for (int i = 0; i < part.Count; i++)
            {
                int their = Rank(part[i].TypeCode);

                if (their >= 0 && their < rank)
                {
                    put = i + 1;
                }
            }

            part.Insert(put, DxfTypedValue.Read(group.Key, group.Value));
        }

        private static int Rank(int code)
        {
            for (int k = 1; k < Order.Count; k++)
            {
                if (Order[k] == code)
                {
                    return k;
                }
            }

            return -1;
        }

        /// <summary>The groups of the MTEXT's embedded object (101 on), which set it in columns from R2018; empty where it has none.</summary>
        private List<DxfTypedValue> EmbeddedGroups()
        {
            var tail = new List<DxfTypedValue>();
            bool embedded = false;

            foreach (DxfTypedValue group in GetOwnGroups(0))
            {
                embedded |= group.TypeCode == 101;

                if (embedded)
                {
                    tail.Add(group);
                }
            }

            return tail;
        }

        /// <summary>
        /// The columns of the MTEXT as a list of codes and values: those of its embedded object from R2018 (71 type, 72 count, 73
        /// auto height, 74 reversed, 44 width, 45 gutter, 46 each height), else those of its extended data of ACAD between
        /// ACAD_MTEXT_COLUMN_INFO_BEGIN and _END, written there as a 1070 naming the code (75 type, 76 count, 79 auto height, 78
        /// reversed, 48 width, 49 gutter, 50 the count of heights) and the value after it, as ezdxf reads them.
        /// </summary>
        private ColumnSet Columns()
        {
            ColumnSet record = RecordColumns();
            ShownContexts contexts = Item == null ? null : Shown(out _);

            if (contexts == null)
            {
                return record;
            }

            ColumnSet held = ContextColumns(contexts.Shown);

            // Before R2018 the record's extended data holds them too, those of the scale 1:1, which can be behind the context:
            // AutoCAD 2021 shows the context's, a defined height of 55 over the 40 of the extended data.
            if (held.Type == DxfColumnType.NoColumns && (record.InXData || contexts.ShownIsDefault))
            {
                return record;
            }

            held.Embedded = record.Embedded;
            held.OfOtherScale = !contexts.ShownIsDefault;
            return held;
        }

        // The columns a context of an annotative MTEXT holds after its sizes: 71 the type, then 72 the count, 44 the width, 45
        // the gutter, 73 auto height, 74 reversed and 46 each height, as AutoCAD 2021 writes them; its 41 is their height.
        private static ColumnSet ContextColumns(DxfItem context)
        {
            var read = new ColumnSet { InContext = true };
            bool own = false;

            foreach (DxfTypedValue group in context.File.GroupsOf(context))
            {
                if (group.TypeCode == 100)
                {
                    own = group.Value.Trim() == ScaleContextMarker;
                    continue;
                }

                if (!own)
                {
                    continue;
                }

                switch (group.TypeCode)
                {
                    case 41:
                        read.Defined = Real(group.Value);
                        break;
                    case 71:
                        read.Type = (DxfColumnType)Whole(group.Value);
                        break;
                    case 72:
                        read.Count = Whole(group.Value);
                        break;
                    case 44:
                        read.Width = Real(group.Value);
                        break;
                    case 45:
                        read.Gutter = Real(group.Value);
                        break;
                    case 73:
                        read.Auto = Whole(group.Value) != 0;
                        break;
                    case 74:
                        read.Reversed = Whole(group.Value) != 0;
                        break;
                    case 46:
                        read.Heights.Add(Real(group.Value));
                        break;
                }
            }

            return read;
        }

        // The groups of columns as a context holds them; 71 0 alone for none.
        private static List<KeyValuePair<int, string>> ContextColumnGroups(ColumnSet columns)
        {
            KeyValuePair<int, string> Group(int code, string value) => new KeyValuePair<int, string>(code, value);
            KeyValuePair<int, string> Count(int code, int value) =>
                Group(code, value.ToString(CultureInfo.InvariantCulture));

            if (columns == null || columns.Type == DxfColumnType.NoColumns)
            {
                return new List<KeyValuePair<int, string>> { Count(71, 0) };
            }

            var groups = new List<KeyValuePair<int, string>>
            {
                Count(71, (int)columns.Type),
                Count(72, columns.Count),
                Group(44, Numbers.Exact(columns.Width + 0.0)),
                Group(45, Numbers.Exact(columns.Gutter + 0.0)),
                Count(73, columns.Auto ? 1 : 0),
                Count(74, columns.Reversed ? 1 : 0),
            };

            if (columns.Type == DxfColumnType.DynamicColumns && !columns.Auto)
            {
                groups.AddRange(columns.Heights.Select(h => Group(46, Numbers.Exact(h + 0.0))));
            }

            return groups;
        }

        // Writes columns into a context from its 71 on, or at its end where it has none; what it holds besides is kept.
        private static void WriteContextColumns(DxfItem context, ColumnSet columns)
        {
            IReadOnlyList<DxfTypedValue> groups = context.File.GroupsOf(context);
            int from = -1;
            int end = 0;
            bool own = false;

            while (end < groups.Count && groups[end].TypeCode < 1000)
            {
                if (groups[end].TypeCode == 100)
                {
                    own = groups[end].Value.Trim() == ScaleContextMarker;
                }
                else if (own && from < 0 && groups[end].TypeCode == 71)
                {
                    from = end;
                }

                end++;
            }

            List<KeyValuePair<int, string>> written = ContextColumnGroups(columns);

            for (int i = from < 0 ? end : from; i < end; i++)
            {
                int code = groups[i].TypeCode;

                if (code != 71 && code != 72 && code != 73 && code != 74 && code != 44 && code != 45 && code != 46)
                {
                    written.Add(new KeyValuePair<int, string>(code, groups[i].Value));
                }
            }

            context.File.ReplaceTail(context, from < 0 ? end : from, written);
        }

        // The columns of every context stretched as a move stretches them: their widths along the words, their heights up.
        private void StretchContextColumns(double across, double up)
        {
            ShownContexts contexts = Shown(out _);

            if (contexts == null || (Math.Abs(across - 1.0) <= 1E-12 && Math.Abs(up - 1.0) <= 1E-12))
            {
                return;
            }

            foreach (DxfItem context in contexts.All)
            {
                ColumnSet held = ContextColumns(context);

                if (held.Type == DxfColumnType.NoColumns)
                {
                    continue;
                }

                held.Width *= across;
                held.Gutter *= across;

                for (int i = 0; i < held.Heights.Count; i++)
                {
                    held.Heights[i] *= up;
                }

                WriteContextColumns(context, held);
            }
        }

        // The width of all the columns, which an annotative MTEXT holds in the context shown.
        private void SetSpan(ColumnSet columns)
        {
            double span = Span(columns);
            ShownContexts contexts = Shown(out ContextGroups shown);

            if (contexts != null && shown.Has(MTextContext.Wide))
            {
                shown.Write(MTextContext.Wide, span);

                if (!contexts.ShownIsDefault)
                {
                    return;
                }
            }

            WrapWidth = span;
        }

        /// <summary>
        /// The columns groups of a context made of the MTEXT, after its 43, and its height of columns (41): 0 and a 71 of 0
        /// where it is in none, as AutoCAD 2021 writes them.
        /// </summary>
        internal (double Height, List<KeyValuePair<int, string>> Groups) ContextColumnsToBe()
        {
            ColumnSet columns = RecordColumns();
            double height = columns.Type == DxfColumnType.NoColumns ? 0.0 : OwnHeight;
            return (height, ContextColumnGroups(columns));
        }

        /// <summary>
        /// What gives the record of an MTEXT, once it is out of annotation, what AutoCAD 2021 keeps of it, that of the context
        /// given: its columns, and at a scale other than the default's its location, direction, width and attachment, its text
        /// height and defined height multiplied by the factor (check G49). The context is read now, the record written when the
        /// action is called. Of the default's context only the columns are written, where the record's are another scale's: AutoCAD
        /// 2021 left in the record of a text of 1:1 and 1:2, saved at 1:2, the columns of 1:2.
        /// </summary>
        internal Action KeptOfContext(DxfItem context, bool isDefault, double factor)
        {
            ContextGroups held = ContextGroups.Read(context, MTextContext.Codes);
            double[] numbers = held.Copy();
            ColumnSet columns = ContextColumns(context);
            // Before R2007, AutoCAD 2021 reads column data alone as no columns (CheckColumnsWritable).
            bool columned = columns.Type != DxfColumnType.NoColumns && Item.File.Supports(1021);

            return () =>
            {
                double defined = Value(46) != null ? OwnHeight : 0.0;

                if (!isDefault)
                {
                    // The sizes are written once, not by property: of 1 717 objects taken out of annotation at 1:2, the 303
                    // MTEXTs in columns wrote their columns again at each.
                    // MTEXTs of linked columns are moved by what each property changes, so theirs are written one by one.
                    _gathered = ColumnTexts().Count == 0 ? new List<KeyValuePair<int, string>>() : null;
                    KeyValuePair<int, string>[] gathered;

                    try
                    {
                        if (held.Has(MTextContext.AtX) && held.Has(MTextContext.AtY))
                        {
                            Location = new GeoPoint3(
                                numbers[MTextContext.AtX],
                                numbers[MTextContext.AtY],
                                held.Value(MTextContext.AtZ, Location.Z)
                            );
                        }

                        if (held.Has(MTextContext.AlongX) && held.Has(MTextContext.AlongY))
                        {
                            Direction = new GeoVector3(
                                numbers[MTextContext.AlongX],
                                numbers[MTextContext.AlongY],
                                held.Value(MTextContext.AlongZ, 0.0)
                            );
                        }

                        if (held.Has(MTextContext.Attached))
                        {
                            Attachment = (DxfAttachmentPoint)(int)numbers[MTextContext.Attached];
                        }

                        TextHeight *= factor;

                        if (!columned)
                        {
                            WrapWidth = held.Value(MTextContext.Wide, WrapWidth);
                            double high = held.Value(MTextContext.High, 0.0);
                            high = high > 0.0 ? high : defined * factor;

                            if (high > 0.0)
                            {
                                Height = high;
                            }
                        }
                    }
                    finally
                    {
                        gathered = _gathered?.ToArray() ?? new KeyValuePair<int, string>[0];
                        _gathered = null;
                    }

                    // Columns written below are written with these.
                    if (!columned)
                    {
                        Set(gathered);
                    }
                    else if (gathered.Length > 0)
                    {
                        SetOwn(gathered);
                    }
                }

                if (!columned)
                {
                    return;
                }

                ColumnSet record = RecordColumns();

                if (
                    isDefault
                    && record.Type == columns.Type
                    && record.Count == columns.Count
                    && Math.Abs(record.Width - columns.Width) <= Tolerance.Default.EqualPoint
                )
                {
                    return;
                }

                // The defined height of columns is the record's at this scale, not the context's 41.
                columns.Defined = defined > 0.0 ? defined * factor : columns.Defined;

                if (defined > 0.0)
                {
                    SetNumber(46, columns.Defined.Value, 0.0);
                }

                WriteRecordColumns(columns, Item.File.Supports(1032));
                WrapWidth = Span(columns);
            };
        }

        /// <summary>
        /// Whether the MTEXT has columns, of its default context, that its record holds in no form. Not where the context shown
        /// is another: the record's sizes are the default's, and the conversion would give it the width of the other's column,
        /// which AutoCAD 2021 then showed at the default scale.
        /// </summary>
        internal bool HasColumnsInContextAlone =>
            Shown(out _) is ShownContexts contexts
            && contexts.ShownIsDefault
            && RecordColumns().Type == DxfColumnType.NoColumns
            && Columns().Type != DxfColumnType.NoColumns;

        /// <summary>
        /// Gives the record of a copy about to be converted to an older version the columns it shows, in the embedded object the
        /// conversion reads; the contexts are left as they are.
        /// </summary>
        internal void PutColumnsInRecord() => WriteRecordColumns(Columns(), true);

        // The columns the MTEXT's record holds.
        private ColumnSet RecordColumns()
        {
            var read = new ColumnSet();
            List<DxfTypedValue> embedded = EmbeddedGroups();

            if (embedded.Count > 0)
            {
                read.Embedded = true;
                bool counted = false;
                double total = 0.0;

                foreach (DxfTypedValue group in embedded)
                {
                    switch (group.TypeCode)
                    {
                        case 71:
                            read.Type = (DxfColumnType)Whole(group.Value);
                            break;
                        case 72:
                            read.Count = Whole(group.Value);
                            counted = true;
                            break;
                        case 73:
                            read.Auto = Whole(group.Value) != 0;
                            break;
                        case 74:
                            read.Reversed = Whole(group.Value) != 0;
                            break;
                        case 44:
                            read.Width = Real(group.Value);
                            break;
                        case 45:
                            read.Gutter = Real(group.Value);
                            break;
                        case 46:
                            read.Heights.Add(Real(group.Value));
                            break;
                        case 41:
                            read.Defined = read.Defined ?? Real(group.Value);
                            break;
                        case 42:
                            total = Real(group.Value);
                            break;
                    }
                }

                // No count, as AutoCAD writes for dynamic columns of auto height: from the heights, else the width of all the
                // columns, as ezdxf works it out.
                if (counted && read.Count == 0)
                {
                    double each = Math.Abs(read.Width + read.Gutter);
                    read.Count =
                        read.Heights.Count > 0 ? read.Heights.Count
                        : total > 0.0 && each > 1E-6
                            ? (int)Math.Round((total + read.Gutter) / each, MidpointRounding.ToEven)
                        : 0;
                }

                return read;
            }

            // Before R2007, which brought columns, AutoCAD 2021 takes the column data for columns only with the MTEXTs of the
            // later columns linked (ACAD_MTEXT_COLUMNS), as it writes them; the data alone it reads as no columns (its 09-d).
            IReadOnlyList<DxfTypedValue> acad = GetXDataForApplication("ACAD");
            bool columns =
                Item.File.Supports(1021)
                || (acad != null && acad.Any(g => g.TypeCode == 1000 && g.Value.Trim() == "ACAD_MTEXT_COLUMNS_BEGIN"));
            bool inside = false;
            bool defined = false;
            int? code = null;
            int heights = 0;

            foreach (DxfTypedValue group in acad ?? new DxfTypedValue[0])
            {
                if (group.TypeCode == 1000)
                {
                    string name = group.Value.Trim();
                    inside =
                        columns
                        && (name == "ACAD_MTEXT_COLUMN_INFO_BEGIN" || (inside && name != "ACAD_MTEXT_COLUMN_INFO_END"));
                    defined =
                        name == "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"
                        || (defined && name != "ACAD_MTEXT_DEFINED_HEIGHT_END");
                    read.InXData |= inside;
                    continue;
                }

                if (defined)
                {
                    read.Defined = group.TypeCode == 1040 ? Real(group.Value) : read.Defined;
                    continue;
                }

                if (!inside)
                {
                    continue;
                }

                if (heights > 0 && group.TypeCode == 1040)
                {
                    read.Heights.Add(Real(group.Value));
                    heights--;
                    continue;
                }

                if (code == null)
                {
                    code = Whole(group.Value);
                    continue;
                }

                switch (code.Value)
                {
                    case 75:
                        read.Type = (DxfColumnType)Whole(group.Value);
                        break;
                    case 76:
                        read.Count = Whole(group.Value);
                        break;
                    case 79:
                        read.Auto = Whole(group.Value) != 0;
                        break;
                    case 78:
                        read.Reversed = Whole(group.Value) != 0;
                        break;
                    case 48:
                        read.Width = Real(group.Value);
                        break;
                    case 49:
                        read.Gutter = Real(group.Value);
                        break;
                    case 50:
                        heights = Whole(group.Value);
                        break;
                }

                code = null;
            }

            return read;
        }

        /// <summary>
        /// Refuses columns given to an MTEXT of a file older than R2007 (AC1021) that links no MTEXTs of its later columns
        /// (<c>ACAD_MTEXT_COLUMNS</c>): AutoCAD 2021 reads the column data of such a file as columns only with them, as it
        /// writes them, and the library makes no column MTEXT.
        /// </summary>
        private void CheckColumnsWritable()
        {
            if (!Item.File.Supports(1021) && !HasBlock("ACAD_MTEXT_COLUMNS"))
            {
                throw new InvalidOperationException(
                    "A DXF older than R2007 (AC1021) keeps an MTEXT's columns with an MTEXT of its own for each column after the first (ACAD_MTEXT_COLUMNS), as AutoCAD writes them, and AutoCAD 2021 reads the column data alone as no columns: the library makes no column MTEXT."
                );
            }
        }

        /// <summary>The columns of the MTEXT, to be changed; refused where it has none.</summary>
        private ColumnSet WithColumns()
        {
            ColumnSet columns = Columns();

            if (columns.Type == DxfColumnType.NoColumns)
            {
                throw new InvalidOperationException(
                    "The MTEXT is in no columns: give it some first, by ColumnType, SetStaticColumns or SetDynamicColumns."
                );
            }

            return columns;
        }

        /// <summary>
        /// Writes the columns of the MTEXT in the form of its file's version, as <see cref="ColumnType"/> says, the other form
        /// taken out; none, or <see cref="DxfColumnType.NoColumns"/>, takes both out. Nothing is written where they are as
        /// they were: a value of the record the same as the one to be written keeps its text.
        /// </summary>
        private void WriteColumns(ColumnSet columns) => WriteColumns(columns, Item.File.Supports(1032));

        private void WriteColumns(ColumnSet columns, bool embedded)
        {
            ShownContexts contexts = Item == null ? null : Shown(out _);
            bool record = true;

            if (contexts != null)
            {
                bool had = RecordColumns().Embedded;
                WriteContextColumns(contexts.Shown, columns);

                // AutoCAD 2021 gives an annotative MTEXT no embedded object; one that has it keeps it as its default context's.
                // Before R2018 the column data of the record are those of the scale 1:1, the one shown, default or not.
                record = RecordColumns().InXData || (contexts.ShownIsDefault && (!embedded || had));
            }

            if (record)
            {
                WriteRecordColumns(columns, embedded);
            }

            HeightToColumns();
        }

        private void WriteRecordColumns(ColumnSet columns, bool embedded)
        {
            if (columns != null && columns.Type == DxfColumnType.NoColumns)
            {
                columns = null;
            }

            WriteEmbedded(embedded ? columns : null);
            WriteColumnData(embedded ? null : columns);
        }

        /// <summary>
        /// Writes the columns in the MTEXT's embedded object as ezdxf and AutoCAD write it from R2018: its attachment (70),
        /// direction (10) and location (11) and width (40) as the MTEXT's own, its column height (41) the MTEXT's
        /// <see cref="Height"/>, the width (42) and height (43) of all the columns, then the columns themselves; none takes the
        /// embedded object out.
        /// </summary>
        private void WriteEmbedded(ColumnSet columns)
        {
            List<DxfTypedValue> own = new List<DxfTypedValue>(GetOwnGroups(0));
            int at = own.FindIndex(g => g.TypeCode == 101);

            if (own.Count == 0 || own[0].TypeCode != 100 || (columns == null && at < 0))
            {
                return;
            }

            List<DxfTypedValue> tail =
                at < 0
                    ? new List<DxfTypedValue> { DxfTypedValue.Read(101, "Embedded Object") }
                    : own.GetRange(at, own.Count - at);
            int end = at < 0 ? own.Count : at;

            if (columns != null)
            {
                // The embedded object repeats the record's own, not an annotative MTEXT's context.
                GeoVector3 direction = OwnDirection;
                GeoPoint3 location = Point(10, Origin);
                double defined = Value(46) != null ? OwnHeight : OneHeight(columns);
                int count = columns.Count;
                double total = count > 0 ? count * columns.Width + (count - 1) * columns.Gutter : 0.0;
                bool manual = columns.Type == DxfColumnType.DynamicColumns && !columns.Auto;
                double height = manual ? (columns.Heights.Count > 0 ? columns.Heights.Max() : 0.0) : defined;

                PutWhole(tail, 70, (int)OwnAttachment);
                PutReal(tail, 10, direction.X);
                PutReal(tail, 20, direction.Y);
                PutReal(tail, 30, direction.Z);
                PutReal(tail, 11, location.X);
                PutReal(tail, 21, location.Y);
                PutReal(tail, 31, location.Z);
                PutReal(tail, 40, WrapWidth);
                PutReal(tail, 41, defined);
                PutReal(tail, 42, total);
                PutReal(tail, 43, height);
                PutWhole(tail, 71, (int)columns.Type);
                PutWhole(tail, 72, count);
                PutReal(tail, 44, columns.Width);
                PutReal(tail, 45, columns.Gutter);
                PutWhole(tail, 73, columns.Auto ? 1 : 0);
                PutWhole(tail, 74, columns.Reversed ? 1 : 0);
                PutHeights(tail, manual ? columns.Heights : new List<double>());
            }
            else
            {
                tail.Clear();
            }

            var codes = new HashSet<int>();
            var run = new List<KeyValuePair<int, string>>();

            for (int i = 1; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);
            }

            foreach (DxfTypedValue group in own.GetRange(1, end - 1).Concat(tail))
            {
                codes.Add(group.TypeCode);
                run.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            ReplaceGroups(0, codes, run.ToArray());
        }

        /// <summary>
        /// Writes the columns in the extended data of ACAD as AutoCAD 2021 writes it before R2018: ACAD_MTEXT_COLUMN_INFO in its
        /// place, or first, and ACAD_MTEXT_DEFINED_HEIGHT after it where the height is above nought, the MTEXT's for columns of
        /// one height, the first column's for columns of their own heights; the linked columns (ACAD_MTEXT_COLUMNS) kept where
        /// they are. None takes the three out. The other data of ACAD is kept as it is.
        /// </summary>
        private void WriteColumnData(ColumnSet columns)
        {
            ColumnSet now = RecordColumns();

            if (
                columns == null
                    ? !now.InXData && !HasBlock("ACAD_MTEXT_DEFINED_HEIGHT") && !HasBlock("ACAD_MTEXT_COLUMNS")
                    : now.InXData && !now.Embedded && SameData(now, columns)
            )
            {
                return;
            }

            IReadOnlyList<DxfTypedValue> acad = GetXDataForApplication("ACAD");
            List<DxfTypedValue> data = acad == null ? new List<DxfTypedValue>() : acad.Skip(1).ToList();
            List<DxfTypedValue> info = null;
            List<DxfTypedValue> height = null;

            if (columns != null)
            {
                bool manual = columns.Type == DxfColumnType.DynamicColumns && !columns.Auto;
                info = new List<DxfTypedValue>
                {
                    new DxfTypedValue(1000, "ACAD_MTEXT_COLUMN_INFO_BEGIN"),
                    new DxfTypedValue(1070, "75"),
                    Short((int)columns.Type),
                    new DxfTypedValue(1070, "79"),
                    Short(columns.Auto ? 1 : 0),
                    new DxfTypedValue(1070, "76"),
                    Short(columns.Count),
                    new DxfTypedValue(1070, "78"),
                    Short(columns.Reversed ? 1 : 0),
                    new DxfTypedValue(1070, "48"),
                    new DxfTypedValue(1040, Numbers.Exact(columns.Width + 0.0)),
                    new DxfTypedValue(1070, "49"),
                    new DxfTypedValue(1040, Numbers.Exact(columns.Gutter + 0.0)),
                };

                if (manual)
                {
                    info.Add(new DxfTypedValue(1070, "50"));
                    info.Add(Short(columns.Heights.Count));
                    info.AddRange(columns.Heights.Select(h => new DxfTypedValue(1040, Numbers.Exact(h + 0.0))));
                }

                info.Add(new DxfTypedValue(1000, "ACAD_MTEXT_COLUMN_INFO_END"));
                double defined = DefinedToWrite(columns);

                if (defined > 0.0)
                {
                    height = new List<DxfTypedValue>
                    {
                        new DxfTypedValue(1000, "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"),
                        new DxfTypedValue(1070, "46"),
                        new DxfTypedValue(1040, Numbers.Exact(defined + 0.0)),
                        new DxfTypedValue(1000, "ACAD_MTEXT_DEFINED_HEIGHT_END"),
                    };
                }
            }

            // Each block of the columns replaced in its place, or taken out; one the data has none of put where AutoCAD writes
            // it: the column info first, the defined height after the linked columns, else after the column info.
            var rest = new List<DxfTypedValue>();
            bool infoPut = false;
            bool heightPut = false;

            for (int i = 0; i < data.Count; i++)
            {
                string block = data[i].TypeCode == 1000 ? data[i].Value.Trim() : null;
                bool isInfo = block == "ACAD_MTEXT_COLUMN_INFO_BEGIN";
                bool isHeight = block == "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN";
                bool isLinks = block == "ACAD_MTEXT_COLUMNS_BEGIN";

                if (!isInfo && !isHeight && !isLinks)
                {
                    rest.Add(data[i]);
                    continue;
                }

                int end = End(data, i);

                if (isInfo && info != null && !infoPut)
                {
                    rest.AddRange(info);
                    infoPut = true;
                }
                else if (isHeight && height != null && !heightPut)
                {
                    rest.AddRange(height);
                    heightPut = true;
                }
                else if (isLinks && columns != null)
                {
                    rest.AddRange(data.GetRange(i, end - i + 1));
                }

                i = end;
            }

            if (info != null && !infoPut)
            {
                rest.InsertRange(0, info);
            }

            if (height != null && !heightPut)
            {
                int links = Find(rest, "ACAD_MTEXT_COLUMNS");
                rest.InsertRange(
                    links >= 0 ? End(rest, links) + 1 : End(rest, Find(rest, "ACAD_MTEXT_COLUMN_INFO")) + 1,
                    height
                );
            }

            var written = new List<DxfTypedValue> { new DxfTypedValue(1001, "ACAD") };
            written.AddRange(rest);
            WriteXData(written, false);

            DxfTypedValue Short(int value) => new DxfTypedValue(1070, value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Whether the columns of the extended data read as those to be written, the defined height among them.</summary>
        private bool SameData(ColumnSet now, ColumnSet columns)
        {
            bool manual = columns.Type == DxfColumnType.DynamicColumns && !columns.Auto;
            double defined = DefinedToWrite(columns);

            return now.Type == columns.Type
                && now.Count == columns.Count
                && now.Auto == columns.Auto
                && now.Reversed == columns.Reversed
                && Same(now.Width, columns.Width)
                && Same(now.Gutter, columns.Gutter)
                && (
                    manual
                        ? now.Heights.Count == columns.Heights.Count
                            && now.Heights.Zip(columns.Heights, Same).All(s => s)
                        : now.Heights.Count == 0
                )
                && (defined > 0.0 ? now.Defined.HasValue && Same(now.Defined.Value, defined) : !now.Defined.HasValue);
        }

        /// <summary>
        /// The height ACAD_MTEXT_DEFINED_HEIGHT holds as AutoCAD 2021 writes it before R2018: the MTEXT's for columns of one
        /// height, the first column's for columns of their own heights; nought, for none, where the height is nought.
        /// </summary>
        private double DefinedToWrite(ColumnSet columns)
        {
            if (columns.Type == DxfColumnType.DynamicColumns && !columns.Auto)
            {
                return columns.Heights.Count > 0 ? columns.Heights[0] : 0.0;
            }

            // The record's 46 is the default context's: of columns read from another context, the context's height.
            return Value(46) != null && !columns.OfOtherScale ? OwnHeight : columns.Defined ?? 0.0;
        }

        /// <summary>The height of one box of columns as read: the defined height, but for dynamic columns of their own heights, which have none.</summary>
        private static double OneHeight(ColumnSet columns) =>
            columns.Type == DxfColumnType.DynamicColumns && !columns.Auto ? 0.0 : columns.Defined ?? 0.0;

        /// <summary>
        /// The width the MTEXT has in its columns, as AutoCAD 2021 writes its group 41: from R2018, in the embedded object, that
        /// of all the columns with the gutters between them, 110 for two columns 50 wide with a gutter of 10; before it, in the
        /// extended data, a column's, 50.
        /// </summary>
        private double Span(ColumnSet columns) => Span(columns, Item.File.Supports(1032));

        private static double Span(ColumnSet columns, bool embedded) =>
            embedded && columns.Count > 1
                ? columns.Count * columns.Width + (columns.Count - 1) * columns.Gutter
                : columns.Width;

        /// <summary>Whether the extended data of ACAD holds a block of a name, between its _BEGIN and _END.</summary>
        private bool HasBlock(string name) =>
            Find((GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList(), name) >= 0;

        /// <summary>Where a block of the extended data of ACAD begins (its 1000 name_BEGIN); -1 where it has none.</summary>
        private static int Find(List<DxfTypedValue> data, string name) =>
            data.FindIndex(g =>
                g.TypeCode == 1000 && string.Equals(g.Value.Trim(), name + "_BEGIN", StringComparison.Ordinal)
            );

        /// <summary>Where the block beginning at a place ends (its 1000 name_END), the last group where it has no end.</summary>
        private static int End(List<DxfTypedValue> data, int begin)
        {
            string name = data[begin].Value.Trim();
            string end = name.Substring(0, name.Length - "_BEGIN".Length) + "_END";
            int at = data.FindIndex(begin + 1, g =>
                g.TypeCode == 1000 && string.Equals(g.Value.Trim(), end, StringComparison.Ordinal)
            );
            return at < 0 ? data.Count - 1 : at;
        }

        /// <summary>Takes a block of a name out of the extended data, and gives where it began; -1 where it had none.</summary>
        private static int Cut(List<DxfTypedValue> data, string name)
        {
            int begin = Find(data, name);

            if (begin >= 0)
            {
                data.RemoveRange(begin, End(data, begin) - begin + 1);
            }

            return begin;
        }

        /// <summary>Sets a number of an embedded object: the text of its first group kept where it reads the same, to the bit; put where ezdxf writes it where it has none.</summary>
        private static void PutReal(List<DxfTypedValue> tail, int code, double value)
        {
            int at = tail.FindIndex(1, g => g.TypeCode == code);

            if (at >= 0 && Numbers.TryRead(tail[at].Value, out double now) && Same(now, value))
            {
                return;
            }

            PutText(tail, code, Numbers.Exact(value + 0.0), at);
        }

        /// <summary>Sets a whole number of an embedded object as <see cref="PutReal"/> sets a number.</summary>
        private static void PutWhole(List<DxfTypedValue> tail, int code, int value)
        {
            int at = tail.FindIndex(1, g => g.TypeCode == code);

            if (
                at >= 0
                && int.TryParse(tail[at].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int now)
                && now == value
            )
            {
                return;
            }

            PutText(tail, code, value.ToString(CultureInfo.InvariantCulture), at);
        }

        private static void PutText(List<DxfTypedValue> tail, int code, string text, int at)
        {
            if (at >= 0)
            {
                tail[at] = DxfTypedValue.Read(code, text);
                return;
            }

            tail.Insert(Place(tail, code), DxfTypedValue.Read(code, text));
        }

        /// <summary>The heights of the columns (46) of an embedded object, each kept where it reads the same, put after the columns' other groups.</summary>
        private static void PutHeights(List<DxfTypedValue> tail, List<double> heights)
        {
            List<int> at = Enumerable.Range(0, tail.Count).Where(i => tail[i].TypeCode == 46).ToList();
            bool same = at.Count == heights.Count;

            for (int i = 0; same && i < at.Count; i++)
            {
                same = Numbers.TryRead(tail[at[i]].Value, out double now) && Same(now, heights[i]);
            }

            if (same)
            {
                return;
            }

            tail.RemoveAll(g => g.TypeCode == 46);
            tail.InsertRange(Place(tail, 46), heights.Select(h => DxfTypedValue.Read(46, Numbers.Exact(h + 0.0))));
        }

        /// <summary>Where a group of an embedded object goes that it has none of: after the last that ezdxf writes before it.</summary>
        private static int Place(List<DxfTypedValue> tail, int code)
        {
            int rank = Array.IndexOf(EmbeddedOrder, code);
            int put = 1;

            for (int i = 1; i < tail.Count; i++)
            {
                int their = Array.IndexOf(EmbeddedOrder, tail[i].TypeCode);

                if (their >= 0 && their <= rank)
                {
                    put = i + 1;
                }
            }

            return put;
        }

        /// <summary>
        /// The columns of an MTEXT as read: their type, count, whether of auto height and reversed, the width of each and of the
        /// gutter, the heights of columns of their own heights, and the height of columns of one height where the record gives
        /// it; and whether they were read from an embedded object or the extended data.
        /// </summary>
        private sealed class ColumnSet
        {
            internal DxfColumnType Type { get; set; }

            internal int Count { get; set; }

            internal bool Auto { get; set; }

            internal bool Reversed { get; set; }

            internal double Width { get; set; }

            internal double Gutter { get; set; }

            internal List<double> Heights { get; } = new List<double>();

            internal double? Defined { get; set; }

            internal bool Embedded { get; set; }

            internal bool InXData { get; set; }

            internal bool InContext { get; set; }

            internal bool OfOtherScale { get; set; }

            /// <summary>The heights of columns of their own heights made as many as the columns, those added of a height given; the rest left alone.</summary>
            internal ColumnSet Pad(double height)
            {
                if (Type == DxfColumnType.DynamicColumns && !Auto)
                {
                    while (Heights.Count < Count)
                    {
                        Heights.Add(height);
                    }

                    if (Heights.Count > Count)
                    {
                        Heights.RemoveRange(Count, Heights.Count - Count);
                    }
                }
                else
                {
                    Heights.Clear();
                }

                return this;
            }
        }

        private static int Whole(string text) =>
            int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

        private static double Real(string text) =>
            Numbers.TryRead(text, out double value) && Guard.IsFinite(value) ? value : 0.0;

        /// <summary>The groups that turn the MTEXT to an angle in a plane: its direction, its angle, or both.</summary>
        private KeyValuePair<int, string>[] Turned(GeoVector3 normal, double angle, bool direction, bool degrees)
        {
            var groups = new List<KeyValuePair<int, string>>();

            if (direction)
            {
                GeoVector3 along = World(normal, new GeoVector3(Math.Cos(angle), Math.Sin(angle), 0.0));
                groups.AddRange(PointChanges(11, new GeoPoint3(along.X, along.Y, along.Z), Origin));
            }

            if (degrees)
            {
                groups.Add(new KeyValuePair<int, string>(50, Numbers.Exact(DxfOcsTransform.Degrees(angle))));
            }

            return groups.ToArray();
        }

        /// <summary>The flags of the background (group 90), the frame (16) among them where the extended data hold it.</summary>
        private int Fill() => MaskFlags() | (HasBlock(TextBorders) ? 16 : 0);

        private int MaskFlags() => WholeOf(Background(90)) ?? 0;

        private static int? WholeOf(string text) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : (int?)null;

        /// <summary>
        /// Whether the drawing keeps a mask in the extended data of ACAD: one of R2000 that takes no true colours, a new one or
        /// a DXF, where AutoCAD 2021 reads and writes it and a DWG saved from it has it.
        /// </summary>
        private bool MaskInData => Item.File.Supports(1015) && !Item.File.TakesTrueColours;

        /// <summary>
        /// Makes a change to the mask where the drawing keeps it: where that is in the extended data (<see cref="MaskInData"/>),
        /// those are turned into the groups of R2004 (<see cref="TakeForm"/>), changed, and turned back. A text of no mask is
        /// given one so, as AutoCAD 2021 gives one.
        /// </summary>
        private void ChangeMask(Action change)
        {
            if (_maskLifted || !MaskInData)
            {
                change();
                return;
            }

            DxfFile file = Item.File;
            TakeForm(file, false, 1018);
            _maskLifted = true;

            try
            {
                change();
            }
            finally
            {
                _maskLifted = false;
                TakeForm(file, false, 1015);
            }
        }

        /// <summary>The transparency of the mask as its record writes it (group 441), nought where it gives none.</summary>
        internal string MaskTransparency => Background(441)?.Trim() ?? "0";

        /// <summary>
        /// Writes the groups of a mask as another record holds it: the flags (90), and where they fill it (1), the colour (63,
        /// and 421 for a true one), the scale (45) and the transparency (441).
        /// </summary>
        internal void TakeMask(int flags, DxfColor colour, string scale, string transparency)
        {
            var groups = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(90, flags.ToString(CultureInfo.InvariantCulture)),
            };

            if ((flags & 1) != 0)
            {
                int index =
                    colour.ColorMethod == DxfColorMethod.ByLayer ? 256
                    : colour.ColorMethod == DxfColorMethod.ByBlock ? 0
                    : colour.ColorIndex;
                groups.Add(new KeyValuePair<int, string>(63, index.ToString(CultureInfo.InvariantCulture)));

                if (colour.IsByColor)
                {
                    groups.Add(
                        new KeyValuePair<int, string>(421, colour.ColorValue.ToString(CultureInfo.InvariantCulture))
                    );
                }

                groups.Add(new KeyValuePair<int, string>(45, scale));
                groups.Add(new KeyValuePair<int, string>(441, transparency));
            }

            Set(groups.ToArray());
        }

        /// <summary>
        /// The text of a group of the background (90, 63, 421, 431, 45, 441): the MTEXT's own, else, in a drawing that keeps the
        /// mask in its extended data (<see cref="MaskInData"/>), what they say.
        /// </summary>
        private string Background(int code)
        {
            string value = Value(code);

            if (value != null || !MaskInData)
            {
                return value;
            }

            IReadOnlyList<DxfTypedValue> data = GetXDataForApplication("ACAD");

            return data == null || !data.Any(IsBackgroundData)
                ? null
                : DxfVersionConverter
                    .FillForm(new[] { new DxfTypedValue(100, "AcDbMText") }.Concat(data), 1018)
                    .TakeWhile(g => g.TypeCode != 1001)
                    .Where(g => g.TypeCode == code)
                    .Select(g => g.Value)
                    .FirstOrDefault();
        }

        /// <summary>
        /// Whether an MTEXT of these flags holds the groups of a background (63, 45, 441): with a mask, and in R2018 with a frame
        /// alone. AutoCAD 2021 discards a drawing that holds them otherwise, or lacks them then.
        /// </summary>
        private bool HasBackgroundGroups(int fill) => (fill & 1) != 0 || ((fill & 16) != 0 && Item.File.Supports(1032));

        /// <summary>Turns the background on where a scale, colour or transparency of it is set, as AutoCAD 2021 does.</summary>
        private void MaskOn()
        {
            if ((Fill() & 1) == 0)
            {
                SetFill(1, true);
            }
        }

        /// <summary>
        /// Writes the frame into the extended data of ACAD, as AutoCAD 2021 saves one before R2013: AutoCAD reads it there, and
        /// takes no flag 16 of a DWG of R2004 to R2010.
        /// </summary>
        private void WriteBorders()
        {
            if (HasBlock(TextBorders))
            {
                return;
            }

            var data = new List<DxfTypedValue>(
                GetXDataForApplication("ACAD") ?? new[] { new DxfTypedValue(1001, "ACAD") }
            )
            {
                new DxfTypedValue(1000, TextBorders + "_BEGIN"),
                new DxfTypedValue(1070, "80"),
                new DxfTypedValue(1070, "16"),
                new DxfTypedValue(1070, "46"),
                new DxfTypedValue(1040, Numbers.Exact(BackgroundScaleFactor)),
                new DxfTypedValue(1070, "81"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1000, TextBorders + "_END"),
            };
            WriteXData(data, false);
        }

        /// <summary>The scale the frame of the extended data holds; null where there is no such frame.</summary>
        private double? BordersScale()
        {
            if (!HasBlock(TextBorders))
            {
                return null;
            }

            List<DxfTypedValue> data = GetXDataForApplication("ACAD").ToList();
            int at = Find(data, TextBorders);

            for (int i = at + 1; at >= 0 && i < End(data, at) - 1; i++)
            {
                if (data[i].TypeCode == 1070 && data[i].Value.Trim() == "46" && data[i + 1].TypeCode == 1040)
                {
                    return Numbers.TryRead(data[i + 1].Value.Trim(), out double scale) ? scale : (double?)null;
                }
            }

            return null;
        }

        /// <summary>Writes the scale into the frame of the extended data, which AutoCAD reads it from.</summary>
        private void ScaleBorders(double scale)
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();
            int at = Find(data, TextBorders);

            for (int i = at + 1; at >= 0 && i < End(data, at) - 1; i++)
            {
                if (data[i].TypeCode == 1070 && data[i].Value.Trim() == "46" && data[i + 1].TypeCode == 1040)
                {
                    data[i + 1] = new DxfTypedValue(1040, Numbers.Exact(scale));
                    WriteXData(data, false);
                    return;
                }
            }
        }

        /// <summary>
        /// Takes the frame of the extended data out, and the polyline it names as its border (1005), which AutoCAD draws for
        /// the releases before the frame and takes out again as it reads the data.
        /// </summary>
        /// <summary>
        /// The handle of the border polyline the frame's extended data names (R2000 to R2013), or null where it names none.
        /// </summary>
        internal string BorderHandle()
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();
            int at = Find(data, TextBorders);
            return at < 0
                ? null
                : data.GetRange(at, End(data, at) - at + 1)
                    .Where(g => g.TypeCode == 1005)
                    .Select(g => g.Value.Trim())
                    .FirstOrDefault(handle => handle != "0");
        }

        /// <summary>
        /// Takes the naming of the border polyline out of the frame's extended data, the frame left as it is: AutoCAD 2021
        /// reads a frame that names none.
        /// </summary>
        internal void ForgetBorder()
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();

            if (TakeOutBorderHandle(data))
            {
                WriteXData(data, false);
            }
        }

        /// <summary>Names <paramref name="handle"/> as the border polyline of the frame, in the extended data that holds it.</summary>
        internal void NameBorder(string handle)
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();
            int at = Find(data, TextBorders);

            if (at < 0)
            {
                return;
            }

            TakeOutBorderHandle(data);
            data.InsertRange(End(data, at), new[] { new DxfTypedValue(1070, "5"), new DxfTypedValue(1005, handle) });
            WriteXData(data, false);
        }

        /// <summary>Takes the 1070 of 5 and the 1005 after it out of the frame's block of <paramref name="data"/>.</summary>
        private static bool TakeOutBorderHandle(List<DxfTypedValue> data)
        {
            int at = Find(data, TextBorders);

            for (int i = at + 1; at >= 0 && i < End(data, at); i++)
            {
                if (data[i].TypeCode == 1005)
                {
                    bool numbered = data[i - 1].TypeCode == 1070 && data[i - 1].Value.Trim() == "5";
                    data.RemoveRange(numbered ? i - 1 : i, numbered ? 2 : 1);
                    return true;
                }
            }

            return false;
        }

        private void RemoveBorders()
        {
            List<DxfTypedValue> data = (GetXDataForApplication("ACAD") ?? new DxfTypedValue[0]).ToList();

            if (Find(data, TextBorders) < 0)
            {
                return;
            }

            string border = BorderHandle();
            Cut(data, TextBorders);
            WriteXData(data, false);

            if (border != null && IsResident && Item.File.Database?.EntityByHandle(border) is DxfPolyline drawn)
            {
                drawn.Erase();
            }
        }

        private void SetFill(int mask, bool on)
        {
            int now = Fill();
            int next = on ? now | mask : now & ~mask;

            // The colour of the drawing is a kind of mask: flag 2 goes with flag 1.
            next =
                mask == 2 && on ? next | 1
                : mask == 1 && !on ? next & ~2
                : next;

            if (next == now)
            {
                return;
            }

            // The frame (16) is not of the mask: a drawing of R2000 keeps it on its own.
            if (mask != 16 && !_maskLifted && MaskInData)
            {
                ChangeMask(() => SetFill(mask, on));
                return;
            }

            Since(1018, "background of an MTEXT");

            if (mask == 16 && !on)
            {
                RemoveBorders();
            }

            // Before R2018 the extended data hold the frame, and before R2013 group 90 none of it.
            int written = next;

            if (!Item.File.Supports(1032) && (next & 16) != 0)
            {
                WriteBorders();
                written = Item.File.Supports(1027) ? next : next & ~16;
            }

            if ((next & 16) != 0 && Item.File.Supports(1032))
            {
                NameMaintenance(IsResident ? Item.File.Database : null);
            }

            if (!HasBackgroundGroups(next))
            {
                Set(
                    new KeyValuePair<int, string>(
                        90,
                        written == 0 ? null : written.ToString(CultureInfo.InvariantCulture)
                    ),
                    new KeyValuePair<int, string>(63, null),
                    new KeyValuePair<int, string>(45, null),
                    new KeyValuePair<int, string>(441, null),
                    new KeyValuePair<int, string>(421, null),
                    new KeyValuePair<int, string>(431, null)
                );
                return;
            }

            // A background on needs its colour and its scale, which AutoCAD refuses the file without: those it reads where
            // there are none, BYLAYER and 1.5, and from R2007 the transparency by layer. A frame alone needs them in a
            // drawing of R2018, where AutoCAD 2021 discards one whose MTEXT has group 90 of 16 and nothing after it, and
            // must not have them in an older one, which it discards with them.
            var groups = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(90, written.ToString(CultureInfo.InvariantCulture)),
            };

            if (Value(63) == null)
            {
                groups.Add(new KeyValuePair<int, string>(63, "256"));
            }

            if (Value(45) == null)
            {
                groups.Add(new KeyValuePair<int, string>(45, "1.5"));
            }

            if (Value(441) == null && Item.File.Supports(1021))
            {
                groups.Add(new KeyValuePair<int, string>(441, "0"));
            }

            Set(groups.ToArray());
        }

        /// <summary>
        /// Names in the header the maintenance release AutoCAD 2021 writes of R2018, where it names an older one or none:
        /// AutoCAD 2021 discards a DXF of R2018 with a framed text whose header names release 0.
        /// </summary>
        private static void NameMaintenance(DxfDatabase database)
        {
            int release = DxfVersions.Maintenance(1032);

            if (database != null && database.LastSavedAsMaintenanceVersion < release)
            {
                database.SetHeader(
                    "$ACADMAINTVER",
                    new DxfTypedValue(90, release.ToString(CultureInfo.InvariantCulture))
                );
            }
        }

        private void Since(int version, string what)
        {
            // A drawing of R2000 opened from a DWG holds backgrounds as R2004 does, and is saved with them as data; so does any
            // other while a change to its mask is made (ChangeMask).
            if (!Item.File.Supports(version) && !(version == 1018 && (Item.File.TakesTrueColours || _maskLifted)))
            {
                string release =
                    version == 1018 ? "R2004"
                    : version == 1021 ? "R2007"
                    : "R2018";
                throw new InvalidOperationException(
                    "A DXF older than "
                        + release
                        + " (AC"
                        + version.ToString(CultureInfo.InvariantCulture)
                        + ") has no "
                        + what
                        + "."
                );
            }
        }
    }
}
