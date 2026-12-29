using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The text style table of a DXF file, as AutoCAD's <c>TextStyleTable</c>: its styles in the order of the file, each a
    /// <see cref="DxfTextStyleTableRecord"/>, found by name and added to.
    /// </summary>
    /// <remarks>
    /// <c>db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "ROMANS", FileName = "romans.shx", TextSize = 2.5 })</c>
    /// adds the style ROMANS of the font romans.shx, its texts 2.5 high.
    /// </remarks>
    public sealed class DxfTextStyleTable : DxfSymbolTable, IEnumerable<DxfTextStyleTableRecord>
    {
        private readonly DxfFile _file;

        internal DxfTextStyleTable(DxfFile file, DxfItem item)
            : base(item)
        {
            _file = file;
        }

        /// <summary>
        /// Gets the style of a name, letters of either case the same.
        /// </summary>
        /// <param name="key">The name.</param>
        /// <returns>The style.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the table has no style of the name.</exception>
        public new DxfTextStyleTableRecord this[string key] => (DxfTextStyleTableRecord)base[key];

        /// <summary>Gets an enumerator over the styles, in the order of the file, those added after them.</summary>
        /// <returns>The enumerator.</returns>
        public new IEnumerator<DxfTextStyleTableRecord> GetEnumerator()
        {
            foreach (DxfItem item in _file.TableItems("STYLE").ToArray())
            {
                yield return DxfTextStyleTableRecord.Of(item);
            }
        }

        IEnumerator<DxfTextStyleTableRecord> IEnumerable<DxfTextStyleTableRecord>.GetEnumerator() => GetEnumerator();

        private protected override IEnumerable<DxfSymbolTableRecord> Records()
        {
            foreach (DxfTextStyleTableRecord record in this)
            {
                yield return record;
            }
        }

        private protected override void AddRecord(DxfSymbolTableRecord record)
        {
            if (!(record is DxfTextStyleTableRecord style))
            {
                throw new ArgumentException(
                    "The text style table takes a DxfTextStyleTableRecord, and was given a "
                        + record.GetType().Name
                        + ".",
                    "value"
                );
            }

            style.AddTo(_file);
        }
    }

    /// <summary>
    /// A text style of a DXF file, as AutoCAD's <c>TextStyleTableRecord</c>, read from its STYLE record: its name, its font,
    /// its height, width and slant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The style ROMANS of the font romans.shx, 2.5 high, three quarters wide and slanted 15 degrees is <c>FileName</c>
    /// romans.shx, <see cref="TextSize"/> 2.5, <see cref="XScale"/> 0.75 and <see cref="ObliquingAngle"/> 0.2618 radians.
    /// </para>
    /// <para>
    /// A style of a file is changed by its setters, its record written anew, every other group kept; a setter given the value
    /// its getter gives changes nothing. A style made in code is of the font txt, its texts of no fixed height, as wide as high
    /// and upright until it is given others, and is written when it is added to a <see cref="DxfTextStyleTable"/>.
    /// </para>
    /// <para>
    /// Renamed, the texts, MTEXTs, attributes and tables written in it and the header's <c>$TEXTSTYLE</c> follow; Standard is
    /// renamed as any other, as AutoCAD 2021's -RENAME renames it. Erased, as
    /// AutoCAD's Text Style dialog deletes one, only where nothing is written in it and it is neither Standard nor current.
    /// </para>
    /// </remarks>
    public sealed class DxfTextStyleTableRecord : DxfSymbolTableRecord
    {
        // The groups of AcDbTextStyleTableRecord in the order AutoCAD writes them, after AcDbSymbolTableRecord.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 100, 2, 70, 40, 41, 50, 71, 42, 3, 4 }
        );

        private const string FontApplication = "ACAD";

        private string _fileName = "txt";
        private string _bigFontFileName = string.Empty;
        private double _textSize;
        private double? _priorSize;
        private double _xScale = 1.0;
        private double _obliquing;
        private bool _vertical;
        private bool _shapeFile;

        // The name of a style made one of shapes, which its record is written without.
        private string _shapeName;
        private byte _flagBits;

        // The records that name a text style by its name (group 7), and the sections they are in.
        private static readonly HashSet<string> Users = new HashSet<string>(StringComparer.Ordinal)
        {
            "TEXT",
            "MTEXT",
            "ATTDEF",
            "ATTRIB",
            "ACAD_TABLE",
            "TABLESTYLE",
        };

        private static readonly string[] Naming = { "ENTITIES", "BLOCKS", "OBJECTS" };

        /// <summary>Whether a group of a record names a text style by its name, as <see cref="Rename"/> renames it.</summary>
        internal static bool NamesStyle(string type, int code) => code == 7 && Users.Contains(type);

        /// <summary>
        /// Initializes a style made in code, to be added to a <see cref="DxfTextStyleTable"/> with its
        /// <see cref="DxfSymbolTableRecord.Name"/> given.
        /// </summary>
        public DxfTextStyleTableRecord() { }

        private DxfTextStyleTableRecord(DxfItem item)
            : base(item) { }

        /// <summary>Gets or sets the file of the style's font (group 3), as AutoCAD's <c>FileName</c>: <c>romans.shx</c>, <c>arial.ttf</c>; empty where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <value>
        /// Set, the file's name; a line break is written <c>^J</c>, as AutoCAD 2021 writes one. Another file takes the style's
        /// typeface (<see cref="Font"/>) away: a style of Arial given romans.shx would else still be drawn in Arial, and AutoCAD
        /// 2021's <c>FileName</c> takes it away so. A TrueType file (.ttf) gives the style its own typeface, as AutoCAD 2021
        /// names it (times.ttf: Times New Roman, 1071 18; arialbd.ttf: Arial bold), where the drawing's
        /// <see cref="DxfDatabase.FontSearchPath"/> finds the file, at once for a style of the drawing and, for one made in code,
        /// as it is added; where it does not, or the style is of no drawing, the style keeps the file alone. A name that differs
        /// in case alone is the same file, and the big font (<see cref="BigFontFileName"/>) leaves the typeface.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public string FileName
        {
            get => Item == null ? _fileName : DxfReader.LineBreaks(Item.File.ValueOf(Item, 3) ?? string.Empty);
            set
            {
                string was = FileName;
                SetText(3, value, ref _fileName, was);

                if (!string.Equals(was, value, StringComparison.OrdinalIgnoreCase))
                {
                    DxfFontDescriptor face = FaceOfTrueType(value, Item?.File);

                    if (face.TypeFace.Length > 0 || Font.TypeFace.Length > 0)
                    {
                        Font = face.TypeFace.Length > 0 ? face : DxfFontDescriptor.Of(string.Empty, 0);
                    }
                }
            }
        }

        /// <summary>
        /// Gets or sets the file of the style's big font (group 4), as AutoCAD's <c>BigFontFileName</c>; empty where the record
        /// gives none. Where the drawing's <see cref="DxfDatabase.FontSearchPath"/> finds it, the letters of the style's texts
        /// are measured in it beside the style's font, as that says: gbcbig.shx's 中 4 high 2.912 wide.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public string BigFontFileName
        {
            get => Item == null ? _bigFontFileName : Item.File.ValueOf(Item, 4) ?? string.Empty;
            set => SetText(4, value, ref _bigFontFileName, BigFontFileName);
        }

        /// <summary>Gets or sets the fixed height of the style's texts (group 40), as AutoCAD's <c>TextSize</c>: nought where each text gives its own.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number of nought or more.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double TextSize
        {
            get => Item == null ? _textSize : Real(40, 0.0);
            set
            {
                if (!Same(value, TextSize))
                {
                    Guard.NonNegative(
                        value,
                        nameof(value),
                        "The height of a style's texts has to be a finite number of nought or more."
                    );
                    SetReal(40, value, ref _textSize);
                }
            }
        }

        /// <summary>Gets or sets how wide the style's letters are for their height (group 41), as AutoCAD's <c>XScale</c>: 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the width set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double XScale
        {
            get => Item == null ? _xScale : Real(41, 1.0);
            set
            {
                if (!Same(value, XScale))
                {
                    Guard.Positive(
                        value,
                        nameof(value),
                        "The width of a style's letters has to be a finite number above nought."
                    );
                    SetReal(41, value, ref _xScale);
                }
            }
        }

        /// <summary>
        /// Gets or sets the slant of the style's letters (group 50) in radians, as AutoCAD's <c>ObliquingAngle</c>: the record
        /// writes degrees, so 0.2618 radians is written as 15.
        /// </summary>
        /// <value>Set, from -85 to 85 degrees, as AutoCAD takes it, in radians; an angle that reads back as the one the style has changes nothing.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the slant set is not a finite number within 85 degrees of upright.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double ObliquingAngle
        {
            get => Item == null ? _obliquing * Math.PI / 180.0 : Real(50, 0.0) * Math.PI / 180.0;
            set
            {
                if (Same(value, ObliquingAngle))
                {
                    return;
                }

                Guard.Finite(value, nameof(value), "A slant has to be a finite number.");

                if (Math.Abs(value) > 85.0 * Math.PI / 180.0 + 1E-12)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A slant is from -85 to 85 degrees, as AutoCAD takes it."
                    );
                }

                SetReal(50, value * 180.0 / Math.PI, ref _obliquing);
            }
        }

        /// <summary>
        /// Gets or sets the height last used with the style (group 42), as AutoCAD's <c>PriorSize</c>. On a style not yet in a
        /// table it reads the value set, else <see cref="TextSize"/> when above nought, else 2.5 on a variable-height style; once
        /// added to a table, an explicit value set before adding is kept, else a fixed-height style starts from
        /// <see cref="TextSize"/> and a variable-height style starts from <c>$TEXTSIZE</c>. A record read from a file with no
        /// group 42 reads 0. Setting it on the drawing's current text style (<c>$TEXTSTYLE</c>) also updates <c>$TEXTSIZE</c>
        /// (bringing an out-of-step pair into step), matching AutoCAD 2021.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the style is erased and the height set differs from its current value.
        /// </exception>
        public double PriorSize
        {
            get => Item == null ? (_priorSize ?? (_textSize > 0.0 ? _textSize : 2.5)) : Real(42, 0.0);
            set
            {
                Guard.Positive(
                    value,
                    nameof(value),
                    "The last height of a style's texts has to be a finite number above nought."
                );

                if (Item == null)
                {
                    _priorSize = value;
                }
                else
                {
                    if (IsErased)
                    {
                        if (Same(value, PriorSize))
                        {
                            return;
                        }

                        throw new InvalidOperationException(
                            "The text style " + Name + " is erased, and is not changed."
                        );
                    }

                    SetPriorSizeDirect(value);
                    DxfDatabase database = Item.File.Database;

                    if (database != null && string.Equals(database.Textstyle, Name, StringComparison.OrdinalIgnoreCase))
                    {
                        database.SetTextsizeDirect(value);
                    }
                }
            }
        }

        /// <summary>Sets group 42 without touching <c>$TEXTSIZE</c>, used when <see cref="DxfDatabase.Textsize"/> syncs the current style.</summary>
        internal void SetPriorSizeDirect(double value)
        {
            if (!Same(value, PriorSize))
            {
                Set(42, Numbers.Exact(value + 0.0));
            }
        }

        /// <summary>Gets or sets the flags of the style's text generation (group 71), as AutoCAD's <c>FlagBits</c>: 2 backwards, 4 upside down.</summary>
        /// <value>Set, 0, 2, 4 or 6, as AutoCAD's Text Style dialog writes them: a style both backwards and upside down is 6.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the flags set have a bit other than 2 and 4.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public byte FlagBits
        {
            get => Item == null ? _flagBits : (byte)Whole(71);
            set
            {
                if ((value & ~6) != 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A style's flags of text generation are 2 (backwards) and 4 (upside down)."
                    );
                }

                if (value == FlagBits)
                {
                    return;
                }

                if (Item == null)
                {
                    _flagBits = value;
                    return;
                }

                Set(71, value.ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Gets or sets whether the style is of shapes, not letters (flag 1 of group 70), as AutoCAD's <c>IsShapeFile</c>.
        /// </summary>
        /// <value>Set, the flag, and the name with it: a style made one of shapes is written without a name, as AutoCAD 2021
        /// writes it, which refuses a DXF holding a style of shapes under a name, and one holding a style of letters under
        /// none. Set back to false, the style has its name again: <c>S1</c> made of shapes reads an empty
        /// <see cref="DxfSymbolTableRecord.Name"/>, and <c>S1</c> once more when it is of letters again. A text written in it
        /// goes on naming <c>S1</c>, as AutoCAD 2021 writes it. A style not yet added keeps its name until it is added.</value>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased; or when it is set to false and has no
        /// name to go back to, as one read of a file without one, or its name is another style's by now.</exception>
        public bool IsShapeFile
        {
            get => Item == null ? _shapeFile : (Flags & 1) != 0;
            set
            {
                if (value == IsShapeFile)
                {
                    return;
                }

                if (Item == null)
                {
                    _shapeFile = value;
                    return;
                }

                string name = value ? string.Empty : NameBack();

                if (value)
                {
                    _shapeName = Name;
                }

                Item.File.SetValues(
                    Item,
                    new[]
                    {
                        new KeyValuePair<int, string>(2, name),
                        new KeyValuePair<int, string>(
                            70,
                            (value ? Flags | 1 : Flags & ~1).ToString(CultureInfo.InvariantCulture)
                        ),
                    },
                    Order,
                    false
                );
            }
        }

        // The name a style of shapes takes on becoming one of letters: the one it has, or had, where no other has it.
        private string NameBack()
        {
            string name = Name.Length > 0 ? Name : _shapeName;

            if (string.IsNullOrEmpty(name))
            {
                throw new InvalidOperationException(
                    "The style of shapes has no name, and AutoCAD takes no style of letters without one."
                );
            }

            foreach (DxfItem other in Item.File.TableItems("STYLE"))
            {
                if (
                    other != Item
                    && string.Equals(
                        DxfReader.NameOf(Item.File.ValueOf(other, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new InvalidOperationException(
                        "The text style table has another style named " + name + " by now."
                    );
                }
            }

            return name;
        }

        /// <summary>Gets or sets whether the style's texts run down (flag 4 of group 70), as AutoCAD's <c>IsVertical</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool IsVertical
        {
            get => Item == null ? _vertical : (Flags & 4) != 0;
            set
            {
                if (value == IsVertical)
                {
                    return;
                }

                if (Item == null)
                {
                    _vertical = value;
                    return;
                }

                Set(70, ((value ? Flags | 4 : Flags & ~4)).ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Gets or sets the TrueType font of the style, as AutoCAD's <c>Font</c>: from the style's extended data of the
        /// application <c>ACAD</c>, its typeface (1000) and its flags (1071), as <see cref="DxfFontDescriptor"/> says; a font of
        /// no typeface where it has none, as a style of an SHX font.
        /// </summary>
        /// <value>
        /// Set, written as AutoCAD writes it, <c>1001 ACAD, 1000 Arial, 1071 34</c>, the data of ACAD replaced; a font of no
        /// typeface takes it out. The font the style has changes nothing. The font's file stays as <see cref="FileName"/> says, where AutoCAD 2021 sets the file of the typeface; AutoCAD draws the typeface either way.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfFontDescriptor Font
        {
            get
            {
                IReadOnlyList<DxfTypedValue> data = GetXDataForApplication(FontApplication);
                string typeFace = null;
                int flags = 0;

                for (int i = 1; data != null && i < data.Count; i++)
                {
                    if (data[i].TypeCode == 1000 && typeFace == null)
                    {
                        typeFace = data[i].Value;
                    }
                    else if (data[i].TypeCode == 1071 && typeFace != null)
                    {
                        int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out flags
                        );
                        break;
                    }
                }

                return DxfFontDescriptor.Of(typeFace ?? string.Empty, flags);
            }
            set
            {
                if (value == Font)
                {
                    return;
                }

                XData =
                    value.TypeFace.Length == 0
                        ? new[] { new DxfTypedValue(1001, FontApplication) }
                        : new[]
                        {
                            new DxfTypedValue(1001, FontApplication),
                            new DxfTypedValue(1000, value.TypeFace),
                            new DxfTypedValue(1071, value.Flags.ToString(CultureInfo.InvariantCulture)),
                        };
            }
        }

        /// <summary>The object of a STYLE record, made once.</summary>
        internal static DxfTextStyleTableRecord Of(DxfItem item) =>
            item.Wrapper as DxfTextStyleTableRecord
            ?? (DxfTextStyleTableRecord)item.KeepWrapper(new DxfTextStyleTableRecord(item));

        /// <summary>Writes the style made in code into a file's text style table, and stands for its record from then on.</summary>
        internal void AddTo(DxfFile file)
        {
            DxfItem item = file.AddTextStyle(
                Name,
                _vertical ? 4 : 0,
                _textSize,
                _xScale,
                _obliquing,
                DxfReader.WithLineBreaks(_fileName),
                _bigFontFileName,
                _priorSize
            );

            if (item == null)
            {
                throw new InvalidOperationException(
                    "The file has no text style table to add the style " + Name + " to."
                );
            }

            Bind(item);

            if (_flagBits != 0)
            {
                Set(71, _flagBits.ToString(CultureInfo.InvariantCulture));
            }

            if (_shapeFile)
            {
                IsShapeFile = true;
            }

            if (Font.TypeFace.Length == 0 && !_shapeFile)
            {
                DxfFontDescriptor face = FaceOfTrueType(_fileName, file);

                if (face.TypeFace.Length > 0)
                {
                    Font = face;
                }
            }
        }

        // The typeface of a .ttf file the drawing's fonts find, as AutoCAD 2021 gives it a style of the file; empty for another
        // file (a .ttc gives none there either), one not found, or where the drawing has no folders of fonts.
        private static DxfFontDescriptor FaceOfTrueType(string fileName, DxfFile file)
        {
            string name = (fileName ?? string.Empty).Trim();
            DxfFonts fonts = file?.Database?.Fonts;

            return fonts != null && name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
                ? fonts.DescriptorOf(name)
                : default;
        }

        /// <summary>
        /// Erases the style from its table, as AutoCAD's <c>Erase</c> of a text style nothing is written in: its STYLE record taken
        /// out, the table's count lowered by one, its handle not given again.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is in no file or is erased already; when it is
        /// Standard or the current style (<c>$TEXTSTYLE</c>), which AutoCAD keeps, or the header's <c>$DIMTXSTY</c>; when a text,
        /// an MTEXT, an attribute or a table is written in it; or when an object of the file points at it, as a dimension style
        /// does by its DIMTXSTY.</exception>
        public override void Erase()
        {
            if (Item == null)
            {
                throw new InvalidOperationException("The text style " + Name + " is in no file to be erased from.");
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The text style " + Name + " is erased already.");
            }

            string name = Name;
            DxfFile file = Item.File;

            if (
                string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase)
                || Names(file, "$TEXTSTYLE", name)
                || Names(file, "$DIMTXSTY", name)
            )
            {
                throw new InvalidOperationException(
                    "The text style " + name + " is Standard or the current style, which AutoCAD keeps."
                );
            }

            if (file.Names(Naming, (type, code) => code == 7 && Users.Contains(type), name) || file.PointedAt(Handle))
            {
                throw new InvalidOperationException(
                    "The text style "
                        + name
                        + " has texts written in it or a style pointing at it, and is not erased, as AutoCAD erases a style only when nothing uses it."
                );
            }

            file.RemoveTableRecord(Item, "STYLE");
        }

        /// <summary>
        /// Renames the style with every reference to it by name: its STYLE record's 2; each group 7 of the texts, MTEXTs,
        /// attributes and tables of model space, paper space and the blocks, and of the table styles; and the header's
        /// <c>$TEXTSTYLE</c> and <c>$DIMTXSTY</c>. A dimension style points at it by its handle, which does not change.
        /// </summary>
        private protected override void Rename(string name)
        {
            DxfSymbolTable.CheckRename(name, "value");
            string old = Name;

            if (IsDependent)
            {
                throw new InvalidOperationException(
                    "The text style " + old + " comes from an external reference, and is renamed in its own drawing."
                );
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The text style " + old + " is erased, and is not changed.");
            }

            if (IsShapeFile)
            {
                throw new InvalidOperationException(
                    "The text style " + old + " is of shapes, whose name AutoCAD keeps."
                );
            }

            DxfFile file = Item.File;

            foreach (DxfItem other in file.TableItems("STYLE"))
            {
                if (
                    other != Item
                    && string.Equals(
                        DxfReader.NameOf(file.ValueOf(other, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ArgumentException(
                        "The text style table has a style named " + name + " already, letters of either case the same.",
                        "value"
                    );
                }
            }

            // A header that gives no current style means Standard by it.
            bool standard = string.Equals(old, "Standard", StringComparison.OrdinalIgnoreCase);
            bool current = Names(file, "$TEXTSTYLE", old) || (standard && file.HeaderOf("$TEXTSTYLE") == null);
            bool dimensions = Names(file, "$DIMTXSTY", old);
            Set(2, name);

            // A text of Standard may name no style (no group 7), and would name one that is not there any more.
            if (standard)
            {
                file.NameUnnamedStyles(name);
            }

            file.Rename(Naming, (type, code) => code == 7 && Users.Contains(type), -1, old, name);

            if (current)
            {
                file.SetHeader("$TEXTSTYLE", new[] { new DxfTypedValue(7, name) });
            }

            if (dimensions)
            {
                file.SetHeader("$DIMTXSTY", new[] { new DxfTypedValue(7, name) });
            }

            GeometryHelperLog.Info(
                "DxfDatabase: the text style " + old + " was renamed " + name + ", with every text written in it."
            );
        }

        /// <summary>Whether a variable of the header names a style by its name, letters of either case the same.</summary>
        private static bool Names(DxfFile file, string variable, string name)
        {
            IReadOnlyList<DxfTypedValue> groups = file.HeaderOf(variable);
            return groups != null
                && groups.Count > 0
                && string.Equals(DxfReader.NameOf(groups[0].Value), name, StringComparison.OrdinalIgnoreCase);
        }

        private void SetText(int code, string value, ref string field, string now)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            // AutoCAD 2021 takes a line break in a style's FileName, and writes it ^J; the big font's is refused as before.
            if (code != 3 && (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0))
            {
                throw new ArgumentException("A file's name is one line, with no line break in it.", nameof(value));
            }

            if (Item == null)
            {
                field = value;
            }
            else if (!string.Equals(value, now, StringComparison.Ordinal))
            {
                Set(code, DxfReader.WithLineBreaks(value));
            }
        }

        private void SetReal(int code, double value, ref double field)
        {
            if (Item == null)
            {
                field = value;
            }
            else
            {
                Set(code, Numbers.Exact(value + 0.0));
            }
        }

        private void Set(int code, string value) =>
            Item.File.SetValues(Item, new[] { new KeyValuePair<int, string>(code, value) }, Order, false);

        private double Real(int code, double fallback) =>
            Numbers.TryRead(Item.File.ValueOf(Item, code), out double value) && Guard.IsFinite(value)
                ? value
                : fallback;

        private int Whole(int code) =>
            int.TryParse(
                Item.File.ValueOf(Item, code)?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value
            )
                ? value
                : 0;

        private static bool Same(double a, double b) =>
            BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
    }
}
