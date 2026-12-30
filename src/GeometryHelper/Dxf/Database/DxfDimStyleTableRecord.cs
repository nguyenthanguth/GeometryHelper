using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A dimension style of a DXF file, as AutoCAD's <c>DimStyleTableRecord</c>, read from its DIMSTYLE record: its name and
    /// its dimension variables, each by its group, <see cref="Dimasz"/> by 41, <see cref="Dimtxt"/> by 140.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The style ISO-25 has arrowheads 2.5 long (<see cref="Dimasz"/>), texts 2.5 high (<see cref="Dimtxt"/>) set 0.625 off the
    /// dimension line (<see cref="Dimgap"/>) and two decimal places (<see cref="Dimdec"/>); a variable its record gives no group
    /// for reads as AutoCAD's own, that of its template acad.dwt: arrowheads 0.18 long, texts 0.18 high, four decimal places.
    /// Values are as AutoCAD's .NET gives them: an angle in radians (<see cref="Dimjogang"/>; the file writes degrees), a colour
    /// as a <see cref="DxfColor"/>, an arrowhead as the block it is drawn with, null for AutoCAD's closed filled one.
    /// </para>
    /// <para>
    /// A style of a file is changed by its setters, its record written anew, every other group kept; a setter given the value
    /// its getter gives changes nothing. A variable a file's version has not, as <see cref="Dimdec"/> (R2000) in one of R12, is
    /// refused there with an <see cref="InvalidOperationException"/>. Each points at a block, a linetype or a text style by its
    /// handle from R2000 on (340 to 347), and at an arrowhead's block by its name (5, 6 and 7) in a file of R12.
    /// </para>
    /// <para>
    /// A style made in code holds AutoCAD's own values until it is given others, and is written whole, every variable its
    /// file's version has, when it is added to a <see cref="DxfDimStyleTable"/>; its handle written as group 105, as AutoCAD
    /// writes a DIMSTYLE's. Renamed, the dimensions, leaders and tolerances drawn in it and the header's <c>$DIMSTYLE</c>
    /// follow; the styles AutoCAD keeps for each kind of dimension of it (<c>GH$0</c>, <c>GH$2</c> of GH) keep their names and
    /// their dimensions, as AutoCAD 2021 leaves them.
    /// </para>
    /// </remarks>
    public sealed class DxfDimStyleTableRecord : DxfSymbolTableRecord
    {
        // The types that name a dimension style by its name (group 3).
        private static readonly HashSet<string> Users = new HashSet<string>(StringComparer.Ordinal)
        {
            "DIMENSION",
            "ARC_DIMENSION",
            "LARGE_RADIAL_DIMENSION",
            "LEADER",
            "TOLERANCE",
        };

        // The sections whose records name a dimension style.
        private static readonly string[] Naming = { "ENTITIES", "BLOCKS" };

        /// <summary>Whether a group of a record of a type names a dimension style by its name.</summary>
        internal static bool NamesDimStyle(string type, int code) => code == 3 && Users.Contains(type);

        private readonly Dictionary<DxfDimVariable, object> _values = new Dictionary<DxfDimVariable, object>();

        /// <summary>
        /// Initializes a dimension style made in code, every variable AutoCAD's own, to be added to a
        /// <see cref="DxfDimStyleTable"/> with its <see cref="DxfSymbolTableRecord.Name"/> given.
        /// </summary>
        public DxfDimStyleTableRecord() { }

        private DxfDimStyleTableRecord(DxfItem item)
            : base(item) { }

        #region The variables

        /// <summary>Gets or sets the decimal places of the angles of angular dimensions (group 179), as AutoCAD's <c>Dimadec</c>; 0 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimadec
        {
            get => (int)Get(V("Dimadec"));
            set => Set(V("Dimadec"), value);
        }

        /// <summary>Gets or sets whether dimensions show their measurement in alternate units as well (group 170), as AutoCAD's <c>Dimalt</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimalt
        {
            get => (bool)Get(V("Dimalt"));
            set => Set(V("Dimalt"), value);
        }

        /// <summary>Gets or sets the decimal places of alternate units (group 171), as AutoCAD's <c>Dimaltd</c>; 2 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public int Dimaltd
        {
            get => (int)Get(V("Dimaltd"));
            set => Set(V("Dimaltd"), value);
        }

        /// <summary>Gets or sets the factor a measurement is multiplied by in alternate units (group 143), as AutoCAD's <c>Dimaltf</c>: 25.4 for inches shown as millimetres, where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimaltf
        {
            get => (double)Get(V("Dimaltf"));
            set => Set(V("Dimaltf"), value);
        }

        /// <summary>Gets or sets the factor a measurement in alternate units under one is multiplied by where <see cref="Dimaltmzs"/> is given and DIMALTZ leaves out leading zeros; 100 where none is given. AutoCAD 2021 applies it twice, once before DIMALTRND and once after: 0.508 with a factor of 7 is written 24.89 (code 295 in a DWG), as AutoCAD's <c>Dimaltmzf</c>. A record keeps it in its data of ACAD, as a DXF file of AutoCAD has no group for it.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style's file is older than R2010 (AC1024), or the style is erased.</exception>
        public double Dimaltmzf
        {
            get => (double)Get(V("Dimaltmzf"));
            set => Set(V("Dimaltmzf"), value);
        }

        /// <summary>Gets or sets the suffix of a measurement in alternate units under one, shown in sub-units (<c>cm</c> where the unit is the metre); empty, no sub-units, where none is given (code 296 in a DWG), as AutoCAD's <c>Dimaltmzs</c>. A record keeps it in its data of ACAD, as a DXF file of AutoCAD has no group for it.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style's file is older than R2010 (AC1024), or the style is erased.</exception>
        public string Dimaltmzs
        {
            get => (string)Get(V("Dimaltmzs"));
            set => Set(V("Dimaltmzs"), value);
        }

        /// <summary>Gets or sets the factor a measurement under one is multiplied by where <see cref="Dimmzs"/> is given and DIMZIN leaves out leading zeros, 0.5 written 50cm with 100 and <c>cm</c>; 100 where none is given (code 297 in a DWG), as AutoCAD's <c>Dimmzf</c>. A record keeps it in its data of ACAD, as a DXF file of AutoCAD has no group for it.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style's file is older than R2010 (AC1024), or the style is erased.</exception>
        public double Dimmzf
        {
            get => (double)Get(V("Dimmzf"));
            set => Set(V("Dimmzf"), value);
        }

        /// <summary>Gets or sets the suffix of a measurement under one, shown in sub-units (<c>cm</c> where the unit is the metre), in place of the suffix of DIMPOST; empty, no sub-units, where none is given (code 298 in a DWG), as AutoCAD's <c>Dimmzs</c>. A record keeps it in its data of ACAD, as a DXF file of AutoCAD has no group for it.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style's file is older than R2010 (AC1024), or the style is erased.</exception>
        public string Dimmzs
        {
            get => (string)Get(V("Dimmzs"));
            set => Set(V("Dimmzs"), value);
        }

        /// <summary>Gets or sets DIMTALN, how tolerances are lined up, as AutoCAD's <c>ToleranceAlignment</c>: 0 at their signs, 1 at their decimal separators (<c>\S+0.2~.-0.1;</c> where 0 writes <c>\S+0.2^ -0.1;</c>); 0 where the record gives none. Kept in the record's data of <c>ACAD_DSTYLE_DIMTALN</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimtaln
        {
            get => (int)Get(DxfDimVariable.Alignment);
            set => Set(DxfDimVariable.Alignment, value);
        }

        /// <summary>Gets or sets what alternate units are rounded to (group 148), as AutoCAD's <c>Dimaltrnd</c>; 0 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public double Dimaltrnd
        {
            get => (double)Get(V("Dimaltrnd"));
            set => Set(V("Dimaltrnd"), value);
        }

        /// <summary>Gets or sets the decimal places of the tolerances in alternate units (group 274), as AutoCAD's <c>Dimalttd</c>; 2 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimalttd
        {
            get => (int)Get(V("Dimalttd"));
            set => Set(V("Dimalttd"), value);
        }

        /// <summary>Gets or sets which zeros of the tolerances in alternate units are left out (group 286), as AutoCAD's <c>Dimalttz</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimalttz
        {
            get => (int)Get(V("Dimalttz"));
            set => Set(V("Dimalttz"), value);
        }

        /// <summary>Gets or sets the units of alternate units (group 273), as AutoCAD's <c>Dimaltu</c>: 2 decimal, where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimaltu
        {
            get => (int)Get(V("Dimaltu"));
            set => Set(V("Dimaltu"), value);
        }

        /// <summary>Gets or sets which zeros of alternate units are left out (group 285), as AutoCAD's <c>Dimaltz</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimaltz
        {
            get => (int)Get(V("Dimaltz"));
            set => Set(V("Dimaltz"), value);
        }

        /// <summary>Gets or sets the prefix and suffix of alternate units (group 4), as AutoCAD's <c>Dimapost</c>: <c>[] in</c> writes the alternate measurement then " in"; empty where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public string Dimapost
        {
            get => (string)Get(V("Dimapost"));
            set => Set(V("Dimapost"), value);
        }

        /// <summary>Gets or sets where the arc symbol of an arc length dimension stands (group 90), as AutoCAD's <c>Dimarcsym</c>: 0 before the text, 1 above it, 2 none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimarcsym
        {
            get => (int)Get(V("Dimarcsym"));
            set => Set(V("Dimarcsym"), value);
        }

        /// <summary>Gets or sets the size of the arrowheads (group 41), as AutoCAD's <c>Dimasz</c>: 2.5 in ISO-25; 0.18 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the size set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimasz
        {
            get => (double)Get(V("Dimasz"));
            set => Set(V("Dimasz"), value);
        }

        /// <summary>Gets or sets what is moved out between the extension lines where text and arrows do not both fit (group 289), as AutoCAD's <c>Dimatfit</c>; 3, the best fit, where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimatfit
        {
            get => (int)Get(V("Dimatfit"));
            set => Set(V("Dimatfit"), value);
        }

        /// <summary>Gets or sets the units of angles (group 275), as AutoCAD's <c>Dimaunit</c>: 0 decimal degrees, 1 degrees, minutes and seconds, 2 grads, 3 radians.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimaunit
        {
            get => (int)Get(V("Dimaunit"));
            set => Set(V("Dimaunit"), value);
        }

        /// <summary>Gets or sets which zeros of angles are left out (group 79), as AutoCAD's <c>Dimazin</c>: 1 leading, 2 trailing, 3 both.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimazin
        {
            get => (int)Get(V("Dimazin"));
            set => Set(V("Dimazin"), value);
        }

        /// <summary>
        /// Gets or sets the block both arrowheads are drawn with (group 342, the name 5 in a file of R12), as AutoCAD's
        /// <c>Dimblk</c> gives its id: <c>_ARCHTICK</c>; null for AutoCAD's closed filled arrowhead, where the record names none.
        /// </summary>
        /// <value>Set, a block of the style's file, or null.</value>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfBlockTableRecord Dimblk
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk"));
            set => Set(V("Dimblk"), value);
        }

        /// <summary>Gets or sets the block of the first arrowhead where <see cref="Dimsah"/> draws them apart (group 343, the name 6 in a file of R12), as AutoCAD's <c>Dimblk1</c>; null for the closed filled one.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfBlockTableRecord Dimblk1
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk1"));
            set => Set(V("Dimblk1"), value);
        }

        /// <summary>Gets or sets the block of the second arrowhead where <see cref="Dimsah"/> draws them apart (group 344, the name 7 in a file of R12), as AutoCAD's <c>Dimblk2</c>; null for the closed filled one.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfBlockTableRecord Dimblk2
        {
            get => (DxfBlockTableRecord)Get(V("Dimblk2"));
            set => Set(V("Dimblk2"), value);
        }

        /// <summary>Gets or sets the centre marks of radial dimensions (group 141), as AutoCAD's <c>Dimcen</c>: above nought a mark that long, below nought a centre line, nought none; 0.09 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the size set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimcen
        {
            get => (double)Get(V("Dimcen"));
            set => Set(V("Dimcen"), value);
        }

        /// <summary>Gets or sets the colour of the dimension lines (group 176), as AutoCAD's <c>Dimclrd</c>; BYBLOCK where the record gives none.</summary>
        /// <value>Set, a colour of the index, BYLAYER or BYBLOCK.</value>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour, which a style's group does not hold.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfColor Dimclrd
        {
            get => (DxfColor)Get(V("Dimclrd"));
            set => Set(V("Dimclrd"), value);
        }

        /// <summary>Gets or sets the colour of the extension lines (group 177), as AutoCAD's <c>Dimclre</c>; BYBLOCK where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfColor Dimclre
        {
            get => (DxfColor)Get(V("Dimclre"));
            set => Set(V("Dimclre"), value);
        }

        /// <summary>Gets or sets the colour of the texts (group 178), as AutoCAD's <c>Dimclrt</c>; BYBLOCK where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public DxfColor Dimclrt
        {
            get => (DxfColor)Get(V("Dimclrt"));
            set => Set(V("Dimclrt"), value);
        }

        /// <summary>Gets or sets the decimal places of measurements (group 271), as AutoCAD's <c>Dimdec</c>: 2 in ISO-25; 4 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimdec
        {
            get => (int)Get(V("Dimdec"));
            set => Set(V("Dimdec"), value);
        }

        /// <summary>Gets or sets how far the dimension line runs past the extension lines where it ends in ticks (group 46), as AutoCAD's <c>Dimdle</c>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimdle
        {
            get => (double)Get(V("Dimdle"));
            set => Set(V("Dimdle"), value);
        }

        /// <summary>Gets or sets how far apart baseline dimensions stand (group 43), as AutoCAD's <c>Dimdli</c>; 0.38 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the spacing set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimdli
        {
            get => (double)Get(V("Dimdli"));
            set => Set(V("Dimdli"), value);
        }

        /// <summary>Gets or sets the decimal separator (group 278, the letter's number), as AutoCAD's <c>Dimdsep</c>: ',' in ISO-25 (44); '.' where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public char Dimdsep
        {
            get => (char)Get(V("Dimdsep"));
            set => Set(V("Dimdsep"), value);
        }

        /// <summary>Gets or sets how far the extension lines run past the dimension line (group 44), as AutoCAD's <c>Dimexe</c>; 0.18 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimexe
        {
            get => (double)Get(V("Dimexe"));
            set => Set(V("Dimexe"), value);
        }

        /// <summary>Gets or sets how far the extension lines stand off the points measured (group 42), as AutoCAD's <c>Dimexo</c>; 0.0625 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the offset set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimexo
        {
            get => (double)Get(V("Dimexo"));
            set => Set(V("Dimexo"), value);
        }

        /// <summary>Gets or sets how fractions are stacked (group 276), as AutoCAD's <c>Dimfrac</c>: 0 horizontal, 1 diagonal, 2 not stacked.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimfrac
        {
            get => (int)Get(V("Dimfrac"));
            set => Set(V("Dimfrac"), value);
        }

        /// <summary>Gets or sets the fixed length of the extension lines where <see cref="DimfxlenOn"/> (group 49), as AutoCAD's <c>Dimfxlen</c>; 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the length set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public double Dimfxlen
        {
            get => (double)Get(V("Dimfxlen"));
            set => Set(V("Dimfxlen"), value);
        }

        /// <summary>Gets or sets whether the extension lines are of the fixed length <see cref="Dimfxlen"/> (group 290), as AutoCAD's <c>DimfxlenOn</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public bool DimfxlenOn
        {
            get => (bool)Get(V("DimfxlenOn"));
            set => Set(V("DimfxlenOn"), value);
        }

        /// <summary>Gets or sets the gap about the text of a dimension (group 147), as AutoCAD's <c>Dimgap</c>: 0.625 in ISO-25; 0.09 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the gap set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimgap
        {
            get => (double)Get(V("Dimgap"));
            set => Set(V("Dimgap"), value);
        }

        /// <summary>
        /// Gets or sets the angle of the jog of a jogged radius dimension (group 50), as AutoCAD's <c>Dimjogang</c>: in radians,
        /// the record writing degrees, so 60 degrees is pi / 3; 45 degrees where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public double Dimjogang
        {
            get => (double)Get(V("Dimjogang"));
            set
            {
                Guard.Finite(value, nameof(value), "The Dimjogang has to be a finite number.");
                Guard.Finite(value * (180.0 / Math.PI), nameof(value), "The Dimjogang has to be a finite number.");
                Set(V("Dimjogang"), value);
            }
        }

        /// <summary>Gets or sets where the text stands along the dimension line (group 280), as AutoCAD's <c>Dimjust</c>: 0 centred, 1 by the first extension line, 2 by the second, 3 and 4 above them.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimjust
        {
            get => (int)Get(V("Dimjust"));
            set => Set(V("Dimjust"), value);
        }

        /// <summary>Gets or sets the block the arrowhead of a leader is drawn with (group 341), as AutoCAD's <c>Dimldrblk</c>; null for the closed filled one.</summary>
        /// <exception cref="ArgumentException">Thrown when the block set is a layout, or of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public DxfBlockTableRecord Dimldrblk
        {
            get => (DxfBlockTableRecord)Get(V("Dimldrblk"));
            set => Set(V("Dimldrblk"), value);
        }

        /// <summary>Gets or sets the factor a length measured is multiplied by (group 144), as AutoCAD's <c>Dimlfac</c>: 100 for a detail drawn at 1:100; 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimlfac
        {
            get => (double)Get(V("Dimlfac"));
            set => Set(V("Dimlfac"), value);
        }

        /// <summary>Gets or sets whether a measurement is shown as its limits, <see cref="Dimtp"/> and <see cref="Dimtm"/> about it (group 72), as AutoCAD's <c>Dimlim</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimlim
        {
            get => (bool)Get(V("Dimlim"));
            set => Set(V("Dimlim"), value);
        }

        /// <summary>Gets or sets the linetype of the first extension line (group 346), as AutoCAD's <c>Dimltex1</c>; null where the record names none.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltex1
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltex1"));
            set => Set(V("Dimltex1"), value);
        }

        /// <summary>Gets or sets the linetype of the second extension line (group 347), as AutoCAD's <c>Dimltex2</c>; null where the record names none.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltex2
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltex2"));
            set => Set(V("Dimltex2"), value);
        }

        /// <summary>Gets or sets the linetype of the dimension line (group 345), as AutoCAD's <c>Dimltype</c>; null where the record names none.</summary>
        /// <exception cref="ArgumentException">Thrown when the linetype set is of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public DxfLinetypeTableRecord Dimltype
        {
            get => (DxfLinetypeTableRecord)Get(V("Dimltype"));
            set => Set(V("Dimltype"), value);
        }

        /// <summary>Gets or sets the units of lengths (group 277), as AutoCAD's <c>Dimlunit</c>: 1 scientific, 2 decimal, 3 engineering, 4 architectural, 5 fractional, 6 Windows desktop.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimlunit
        {
            get => (int)Get(V("Dimlunit"));
            set => Set(V("Dimlunit"), value);
        }

        /// <summary>Gets or sets the lineweight of the dimension lines (group 371), as AutoCAD's <c>Dimlwd</c>; <see cref="DxfLineWeight.ByBlock"/> where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public DxfLineWeight Dimlwd
        {
            get => (DxfLineWeight)Get(V("Dimlwd"));
            set => Set(V("Dimlwd"), value);
        }

        /// <summary>Gets or sets the lineweight of the extension lines (group 372), as AutoCAD's <c>Dimlwe</c>; <see cref="DxfLineWeight.ByBlock"/> where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public DxfLineWeight Dimlwe
        {
            get => (DxfLineWeight)Get(V("Dimlwe"));
            set => Set(V("Dimlwe"), value);
        }

        /// <summary>Gets or sets the prefix and suffix of measurements (group 3), as AutoCAD's <c>Dimpost</c>: <c>&lt;&gt; mm</c> writes the measurement then " mm"; empty where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the text set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the text set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public string Dimpost
        {
            get => (string)Get(V("Dimpost"));
            set => Set(V("Dimpost"), value);
        }

        /// <summary>Gets or sets what measurements are rounded to (group 45), as AutoCAD's <c>Dimrnd</c>: 0.5 rounds 12.3 to 12.5; 0 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimrnd
        {
            get => (double)Get(V("Dimrnd"));
            set => Set(V("Dimrnd"), value);
        }

        /// <summary>Gets or sets whether the two arrowheads are drawn apart, by <see cref="Dimblk1"/> and <see cref="Dimblk2"/> (group 173), as AutoCAD's <c>Dimsah</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimsah
        {
            get => (bool)Get(V("Dimsah"));
            set => Set(V("Dimsah"), value);
        }

        /// <summary>Gets or sets the scale of every size of the style (group 40), as AutoCAD's <c>Dimscale</c>: 100 for a drawing plotted at 1:100; 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the scale set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimscale
        {
            get => (double)Get(V("Dimscale"));
            set => Set(V("Dimscale"), value);
        }

        /// <summary>Gets or sets whether the first half of the dimension line is left out (group 281), as AutoCAD's <c>Dimsd1</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public bool Dimsd1
        {
            get => (bool)Get(V("Dimsd1"));
            set => Set(V("Dimsd1"), value);
        }

        /// <summary>Gets or sets whether the second half of the dimension line is left out (group 282), as AutoCAD's <c>Dimsd2</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public bool Dimsd2
        {
            get => (bool)Get(V("Dimsd2"));
            set => Set(V("Dimsd2"), value);
        }

        /// <summary>Gets or sets whether the first extension line is left out (group 75), as AutoCAD's <c>Dimse1</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimse1
        {
            get => (bool)Get(V("Dimse1"));
            set => Set(V("Dimse1"), value);
        }

        /// <summary>Gets or sets whether the second extension line is left out (group 76), as AutoCAD's <c>Dimse2</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimse2
        {
            get => (bool)Get(V("Dimse2"));
            set => Set(V("Dimse2"), value);
        }

        /// <summary>Gets or sets whether arrowheads that do not fit between the extension lines are left out (group 175), as AutoCAD's <c>Dimsoxd</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimsoxd
        {
            get => (bool)Get(V("Dimsoxd"));
            set => Set(V("Dimsoxd"), value);
        }

        /// <summary>Gets or sets where the text stands across the dimension line (group 77), as AutoCAD's <c>Dimtad</c>: 0 centred on it, 1 above it, 2 on the side away from the points, 3 as JIS, 4 below.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public int Dimtad
        {
            get => (int)Get(V("Dimtad"));
            set => Set(V("Dimtad"), value);
        }

        /// <summary>Gets or sets the decimal places of tolerances (group 272), as AutoCAD's <c>Dimtdec</c>; 4 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimtdec
        {
            get => (int)Get(V("Dimtdec"));
            set => Set(V("Dimtdec"), value);
        }

        /// <summary>Gets or sets the height of tolerances and fractions for that of the text (group 146), as AutoCAD's <c>Dimtfac</c>: 0.8 makes them 2 high under a text 2.5 high; 1 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the factor set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtfac
        {
            get => (double)Get(V("Dimtfac"));
            set => Set(V("Dimtfac"), value);
        }

        /// <summary>Gets or sets the background of the text (group 69), as AutoCAD's <c>Dimtfill</c>: 0 none, 1 the drawing's background, 2 <see cref="Dimtfillclr"/>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public int Dimtfill
        {
            get => (int)Get(V("Dimtfill"));
            set => Set(V("Dimtfill"), value);
        }

        /// <summary>Gets or sets the colour of the background of the text where <see cref="Dimtfill"/> is 2 (the record's second group 70, the first being its flags), as AutoCAD's <c>Dimtfillclr</c>; BYBLOCK where the record gives none.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is a true colour: group 70 holds an index alone, and
        /// AutoCAD 2021 itself writes a DIMTFILLCLR of (12, 34, 56) as 158 in a DXF of R2007 and later, the colour lost.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2007.</exception>
        public DxfColor Dimtfillclr
        {
            get => (DxfColor)Get(V("Dimtfillclr"));
            set => Set(V("Dimtfillclr"), value);
        }

        /// <summary>Gets or sets whether a text between the extension lines stands level (group 73), as AutoCAD's <c>Dimtih</c>; true where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimtih
        {
            get => (bool)Get(V("Dimtih"));
            set => Set(V("Dimtih"), value);
        }

        /// <summary>Gets or sets whether the text is kept between the extension lines (group 174), as AutoCAD's <c>Dimtix</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimtix
        {
            get => (bool)Get(V("Dimtix"));
            set => Set(V("Dimtix"), value);
        }

        /// <summary>Gets or sets the lower tolerance (group 48), as AutoCAD's <c>Dimtm</c>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtm
        {
            get => (double)Get(V("Dimtm"));
            set => Set(V("Dimtm"), value);
        }

        /// <summary>Gets or sets what moving the text does (group 279), as AutoCAD's <c>Dimtmove</c>: 0 moves the dimension line with it, 1 adds a leader, 2 moves it freely.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimtmove
        {
            get => (int)Get(V("Dimtmove"));
            set => Set(V("Dimtmove"), value);
        }

        /// <summary>Gets or sets whether a dimension line is drawn between the extension lines though the text stands outside (group 172), as AutoCAD's <c>Dimtofl</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimtofl
        {
            get => (bool)Get(V("Dimtofl"));
            set => Set(V("Dimtofl"), value);
        }

        /// <summary>Gets or sets whether a text outside the extension lines stands level (group 74), as AutoCAD's <c>Dimtoh</c>; true where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimtoh
        {
            get => (bool)Get(V("Dimtoh"));
            set => Set(V("Dimtoh"), value);
        }

        /// <summary>Gets or sets whether tolerances are shown after the measurement (group 71), as AutoCAD's <c>Dimtol</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public bool Dimtol
        {
            get => (bool)Get(V("Dimtol"));
            set => Set(V("Dimtol"), value);
        }

        /// <summary>Gets or sets where tolerances stand against the measurement (group 283), as AutoCAD's <c>Dimtolj</c>: 0 bottom, 1 middle, 2 top; 1 where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimtolj
        {
            get => (int)Get(V("Dimtolj"));
            set => Set(V("Dimtolj"), value);
        }

        /// <summary>Gets or sets the upper tolerance (group 47), as AutoCAD's <c>Dimtp</c>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtp
        {
            get => (double)Get(V("Dimtp"));
            set => Set(V("Dimtp"), value);
        }

        /// <summary>Gets or sets the size of the ticks drawn in place of arrowheads (group 142), as AutoCAD's <c>Dimtsz</c>: nought draws arrowheads.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the size set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtsz
        {
            get => (double)Get(V("Dimtsz"));
            set => Set(V("Dimtsz"), value);
        }

        /// <summary>Gets or sets how far a centred text stands above or below the dimension line, in heights of the text (group 145), as AutoCAD's <c>Dimtvp</c>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number set is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtvp
        {
            get => (double)Get(V("Dimtvp"));
            set => Set(V("Dimtvp"), value);
        }

        /// <summary>Gets or sets the text style of the texts (group 340), as AutoCAD's <c>Dimtxsty</c> gives its id; null where the record names none.</summary>
        /// <exception cref="ArgumentException">Thrown when the style set is of another file.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dimension style is erased, or its file is older than R2000.</exception>
        public DxfTextStyleTableRecord Dimtxsty
        {
            get => (DxfTextStyleTableRecord)Get(V("Dimtxsty"));
            set => Set(V("Dimtxsty"), value);
        }

        /// <summary>Gets or sets the height of the texts (group 140), as AutoCAD's <c>Dimtxt</c>: 2.5 in ISO-25; 0.18 where the record gives none.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the height set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public double Dimtxt
        {
            get => (double)Get(V("Dimtxt"));
            set => Set(V("Dimtxt"), value);
        }

        /// <summary>
        /// Gets or sets whether the text of a dimension reads from right to left (group 294), as AutoCAD's
        /// <c>Dimtxtdirection</c>: true for the scripts written that way, Arabic or Hebrew; false where the record gives none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2010.</exception>
        public bool Dimtxtdirection
        {
            get => (bool)Get(V("Dimtxtdirection"));
            set => Set(V("Dimtxtdirection"), value);
        }

        /// <summary>Gets or sets which zeros of tolerances are left out (group 284), as AutoCAD's <c>Dimtzin</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public int Dimtzin
        {
            get => (int)Get(V("Dimtzin"));
            set => Set(V("Dimtzin"), value);
        }

        /// <summary>Gets or sets whether the text is placed by the user as the dimension line is (group 288), as AutoCAD's <c>Dimupt</c>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased, or its file is older than R2000.</exception>
        public bool Dimupt
        {
            get => (bool)Get(V("Dimupt"));
            set => Set(V("Dimupt"), value);
        }

        /// <summary>Gets or sets which zeros of measurements are left out (group 78), as AutoCAD's <c>Dimzin</c>: 8 leaves trailing zeros out, so that 12.50 is 12.5.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is erased.</exception>
        public int Dimzin
        {
            get => (int)Get(V("Dimzin"));
            set => Set(V("Dimzin"), value);
        }

        /// <summary>
        /// Gets the block an arrowhead is drawn with, as AutoCAD's <c>GetArrowId</c> gives its id: <see cref="Dimblk1"/> or
        /// <see cref="Dimblk2"/> where <see cref="Dimsah"/> draws them apart, else <see cref="Dimblk"/>.
        /// </summary>
        /// <param name="whichArrow">The arrowhead.</param>
        /// <returns>The block; null for AutoCAD's closed filled arrowhead.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the arrowhead is not one of <see cref="DxfDimArrowFlag"/>.</exception>
        public DxfBlockTableRecord GetArrow(DxfDimArrowFlag whichArrow)
        {
            if (whichArrow != DxfDimArrowFlag.FirstArrow && whichArrow != DxfDimArrowFlag.SecondArrow)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(whichArrow),
                    whichArrow,
                    "The arrowhead is the first or the second."
                );
            }

            if (!Dimsah)
            {
                return Dimblk;
            }

            return whichArrow == DxfDimArrowFlag.FirstArrow ? Dimblk1 : Dimblk2;
        }

        #endregion

        #region Erasing and renaming

        /// <summary>
        /// Erases the style from its table, as AutoCAD's <c>Erase</c> of a dimension style nothing is drawn in: its DIMSTYLE
        /// record taken out, the table's count lowered by one, its handle not given again.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the style is in no file or is erased already; when it is
        /// Standard or the current style (<c>$DIMSTYLE</c>), which AutoCAD keeps; or when a dimension, a leader or a tolerance
        /// is drawn in it.</exception>
        public override void Erase()
        {
            if (Item == null)
            {
                throw new InvalidOperationException(
                    "The dimension style " + Name + " is in no file to be erased from."
                );
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The dimension style " + Name + " is erased already.");
            }

            string name = Name;
            DxfFile file = Item.File;

            if (string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase) || IsCurrent(file, name))
            {
                throw new InvalidOperationException(
                    "The dimension style " + name + " is Standard or the current style, which AutoCAD keeps."
                );
            }

            if (file.Names(Naming, (type, code) => code == 3 && Users.Contains(type), name))
            {
                throw new InvalidOperationException(
                    "The dimension style "
                        + name
                        + " has dimensions, leaders or tolerances drawn in it, and is not erased, as AutoCAD erases a style only when nothing uses it."
                );
            }

            Remove();
        }

        /// <summary>Takes the style out of its table and the table's list, as <see cref="Erase"/> does once nothing is drawn in it.</summary>
        internal void Remove()
        {
            string handle = Handle;
            DxfFile file = Item.File;
            file.RemoveTableRecord(Item, "DIMSTYLE");
            DxfDimStyleTable.ListHandle(file, handle, false);
        }

        /// <summary>
        /// Renames the style with every reference to it: its DIMSTYLE record's 2; each group 3 of the dimensions, leaders and
        /// tolerances of model space, paper space and the blocks drawn in it; and <c>$DIMSTYLE</c>. A style AutoCAD keeps for a
        /// kind of dimension of it (<c>GH$0</c> of GH) is a record of its own and stays as it is, as AutoCAD 2021's RENAME leaves it.
        /// </summary>
        private protected override void Rename(string name)
        {
            DxfSymbolTable.CheckRename(name, "value");
            string old = Name;

            if (IsDependent)
            {
                throw new InvalidOperationException(
                    "The dimension style "
                        + old
                        + " comes from an external reference, and is renamed in its own drawing."
                );
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The dimension style " + old + " is erased, and is not changed.");
            }

            DxfFile file = Item.File;
            foreach (DxfItem other in file.TableItems("DIMSTYLE"))
            {
                string otherName = DxfReader.NameOf(file.ValueOf(other, 2) ?? string.Empty);

                if (other != Item && string.Equals(otherName, name, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        "The dimension style table has a style named "
                            + name
                            + " already, letters of either case the same.",
                        "value"
                    );
                }
            }

            bool current = IsCurrent(file, old);
            SetName(Item, name);
            file.Rename(Naming, (type, code) => code == 3 && Users.Contains(type), -1, old, name);

            if (current)
            {
                file.SetHeader("$DIMSTYLE", new[] { new DxfTypedValue(2, name) });
            }

            GeometryHelperLog.Info(
                "DxfDatabase: the dimension style "
                    + old
                    + " was renamed "
                    + name
                    + ", with every dimension drawn in it."
            );
        }

        /// <summary>
        /// Renames the styles given together, each as <see cref="DxfSymbolTableRecord.Name"/> renames one, in the order given, but
        /// the dimensions are walked once for them all, not once for each (14 styles in a drawing of 43 MB: 1.3 s one by one,
        /// 0.1 s together). The file written is the one renaming them one by one gives. Where a new name is one a style of the
        /// table has, or two styles are given the same, nothing is worked out together: they are renamed one by one, and the
        /// refusal of that is raised.
        /// </summary>
        /// <param name="file">The file of the styles.</param>
        /// <param name="styles">The styles to rename: each one of the file, not from an external reference.</param>
        /// <param name="renamed">The new name of each style by its old name, letters of either case the same; a style whose name is
        /// not in it is left as it is.</param>
        internal static void Rename(
            DxfFile file,
            IReadOnlyList<DxfDimStyleTableRecord> styles,
            IReadOnlyDictionary<string, string> renamed
        )
        {
            var items = new List<DxfItem>(file.TableItems("DIMSTYLE"));
            var names = new List<string>(items.Count);
            var index = new Dictionary<DxfItem, int>();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool together = true;

            foreach (DxfItem item in items)
            {
                string name = DxfReader.NameOf(file.ValueOf(item, 2) ?? string.Empty);
                together &= taken.Add(name);
                index[item] = names.Count;
                names.Add(name);
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var written = new List<KeyValuePair<DxfItem, string>>();
            IReadOnlyList<DxfTypedValue> header = file.HeaderOf("$DIMSTYLE");
            string current = header != null && header.Count > 0 ? DxfReader.NameOf(header[0].Value) : null;
            bool setCurrent = false;

            // The renamings as they follow one another.
            foreach (DxfDimStyleTableRecord style in styles)
            {
                int at = index[style.Item];
                string old = names[at];

                if (!renamed.TryGetValue(old, out string to) || string.Equals(old, to, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!taken.Add(to))
                {
                    together = false;
                    break;
                }

                map[old] = to;
                written.Add(new KeyValuePair<DxfItem, string>(items[at], to));
                names[at] = to;

                if (current != null && string.Equals(current, old, StringComparison.OrdinalIgnoreCase))
                {
                    current = to;
                    setCurrent = true;
                }
            }

            if (!together)
            {
                foreach (DxfDimStyleTableRecord style in styles)
                {
                    if (renamed.TryGetValue(style.Name, out string to))
                    {
                        style.Name = to;
                    }
                }

                return;
            }

            foreach (KeyValuePair<DxfItem, string> style in written)
            {
                SetName(style.Key, style.Value);
            }

            if (map.Count > 0)
            {
                file.Rename(Naming, (type, code) => code == 3 && Users.Contains(type), -1, map);
            }

            if (setCurrent)
            {
                file.SetHeader("$DIMSTYLE", new[] { new DxfTypedValue(2, current) });
            }
        }

        private static bool IsCurrent(DxfFile file, string name)
        {
            IReadOnlyList<DxfTypedValue> current = file.HeaderOf("$DIMSTYLE");
            return current != null
                && current.Count > 0
                && string.Equals(DxfReader.NameOf(current[0].Value), name, StringComparison.OrdinalIgnoreCase);
        }

        private static void SetName(DxfItem item, string name)
        {
            var groups = new DxfDimGroups(item);
            groups.Set(2, name, groups.All, DxfDimVariable.StyleOrder);
            groups.Write(DxfDimVariable.StyleOrder);
        }

        #endregion

        #region Reading and writing

        /// <summary>The object of a DIMSTYLE record, made once.</summary>
        internal static DxfDimStyleTableRecord Of(DxfItem item) =>
            item.Wrapper as DxfDimStyleTableRecord
            ?? (DxfDimStyleTableRecord)item.KeepWrapper(new DxfDimStyleTableRecord(item));

        /// <summary>
        /// The value of a variable, as AutoCAD's .NET gives it: of the record's group, AutoCAD's own where it has none; of one
        /// made in code, the value it was given or AutoCAD's own. A reference is the record it points at, null where it points
        /// at none the file has.
        /// </summary>
        internal object Get(DxfDimVariable variable)
        {
            if (Item == null)
            {
                return _values.TryGetValue(variable, out object value) ? value
                    : variable.IsReference ? null
                    : variable.Read(null);
            }

            string text = Text(variable);

            // A record with no 340 reads as of the style Standard, by name, as AutoCAD 2021 reads it.
            if (text == null && variable.Kind == DxfDimKind.TextStyle && Item.File.Supports(variable.Since))
            {
                return Item.File.Database?.TextStyleTable.Named("Standard") as DxfTextStyleTableRecord;
            }

            return variable.IsReference ? Resolve(Item.File, variable, text) : variable.Read(text);
        }

        /// <summary>Keeps a value of a variable in a style made in code, as <see cref="DxfDimension.GetDimstyleData"/> gives it.</summary>
        internal void Keep(DxfDimVariable variable, object value) => _values[variable] = value;

        /// <summary>The text of a variable's group in the record; null where it has none, or the file's version has not the variable.</summary>
        internal string Text(DxfDimVariable variable)
        {
            if (!Item.File.Supports(variable.Since))
            {
                return null;
            }

            if (variable.InData)
            {
                return variable.IsAlignment ? DxfDimension.AlignmentOf(this) : DxfDimension.Listed(this, variable.Code);
            }

            DxfDimGroups groups = Read();

            if (variable.Second)
            {
                int at = groups.Find(70, groups.All, 1);
                return at < 0 ? null : groups.List[at].Value;
            }

            return groups.Text(variable.CodeIn(!Item.File.Supports(1015)), groups.All);
        }

        // The record's groups as they were last read, kept until the records of its file next change, as a leader keeps its
        // curve: each variable read the whole record anew, 74 times for one GetDimstyleData.
        private Reading _read;

        /// <summary>The record's own groups as the file has them now, to be read and not changed: those read last where the file has not changed since.</summary>
        private DxfDimGroups Read()
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Reading read = Volatile.Read(ref _read);

            if (read == null || !ReferenceEquals(read.Item, item) || read.Edits != edits)
            {
                read = new Reading(item, edits, new DxfDimGroups(item));
                Volatile.Write(ref _read, read);
            }

            return read.Groups;
        }

        /// <summary>What <see cref="Read"/> keeps of the record: its groups, and the item and count of changes they were read at.</summary>
        private sealed class Reading
        {
            internal Reading(DxfItem item, int edits, DxfDimGroups groups)
            {
                Item = item;
                Edits = edits;
                Groups = groups;
            }

            internal DxfItem Item { get; }

            internal int Edits { get; }

            internal DxfDimGroups Groups { get; }
        }

        /// <summary>
        /// Sets a variable: nothing where the value is the one it has; for one made in code, kept; for one of a file, its group
        /// written in its place, put in where AutoCAD writes it where the record has none.
        /// </summary>
        private void Set(DxfDimVariable variable, object value)
        {
            // The value read changes nothing, whatever the file holds, as a DIMLWD of 7; another is checked before it is written.
            if (variable.SameValue(value, Get(variable)))
            {
                return;
            }

            variable.Check(value, nameof(value));

            if (Item == null)
            {
                _values[variable] = value;
                return;
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The dimension style " + Name + " is erased, and is not changed.");
            }

            DxfFile file = Item.File;
            file.Requires(variable.Since, variable.Name.ToUpperInvariant(), variable.SinceSaid);
            bool r12 = !file.Supports(1015);
            string text = variable.IsReference
                ? Reference(file, variable, (DxfDBObject)value, r12, nameof(value))
                : variable.Write(value);

            if (variable.InData)
            {
                WriteData(variable, text);
                return;
            }

            var groups = new DxfDimGroups(Item);

            if (variable.Second)
            {
                int at = groups.Find(70, groups.All, 1);

                if (at >= 0)
                {
                    groups.List[at] = new KeyValuePair<int, string>(70, text);
                }
                else
                {
                    groups.Insert(
                        groups.Place(71, groups.All, DxfDimVariable.StyleOrder),
                        new KeyValuePair<int, string>(70, text)
                    );
                }
            }
            else
            {
                groups.Set(variable.CodeIn(r12), text, groups.All, DxfDimVariable.StyleOrder);
            }

            groups.Write(DxfDimVariable.StyleOrder);
        }

        private void WriteData(DxfDimVariable variable, string text)
        {
            if (variable.IsAlignment)
            {
                DxfDimension.WriteAlignment(this, text);
            }
            else
            {
                DxfDimension.WriteListed(this, variable, text, false);
            }
        }

        /// <summary>
        /// The text a reference is written as in a file: a record's handle from R2000 on, a block's name in a file of R12; null
        /// for none.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the record is of another file, or has no handle where one is needed.</exception>
        internal static string Reference(
            DxfFile file,
            DxfDimVariable variable,
            DxfDBObject value,
            bool r12,
            string parameter
        )
        {
            if (value == null)
            {
                return null;
            }

            DxfFile of = value is DxfBlockTableRecord block ? block.File : value.Item?.File;

            if (of != file || value.IsErased)
            {
                throw new ArgumentException(
                    "The " + variable.Name + " is a record of the same drawing as the style, and not erased.",
                    parameter
                );
            }

            if (r12)
            {
                return ((DxfSymbolTableRecord)value).Name;
            }

            string handle = value.Handle;

            if (handle == null)
            {
                throw new ArgumentException(
                    "The "
                        + variable.Name
                        + " points at its record by a handle, and "
                        + ((DxfSymbolTableRecord)value).Name
                        + " has none.",
                    parameter
                );
            }

            return handle;
        }

        /// <summary>
        /// The record a reference's text names in a file: by handle from R2000 on (nought for none), a block by its name in a file
        /// of R12, AutoCAD's arrowhead names among them (<c>ARCHTICK</c> for the block <c>_ARCHTICK</c>); null where the file has
        /// none.
        /// </summary>
        internal static DxfDBObject Resolve(DxfFile file, DxfDimVariable variable, string text)
        {
            string value = text?.Trim();

            if (string.IsNullOrEmpty(value) || value == "0")
            {
                return null;
            }

            if (variable.Kind == DxfDimKind.Block)
            {
                DxfDatabase database = file.Database;

                if (database == null)
                {
                    return null;
                }

                if (file.Supports(1015))
                {
                    foreach (DxfBlockTableRecord block in database.BlockTable)
                    {
                        if (DxfDatabase.SameHandle(block.Handle, value))
                        {
                            return block;
                        }
                    }

                    return null;
                }

                string name = DxfReader.NameOf(value);
                return database.BlockTable.Has(name) ? database.BlockTable[name]
                    : database.BlockTable.Has("_" + name) ? database.BlockTable["_" + name]
                    : null;
            }

            string table = variable.Kind == DxfDimKind.Linetype ? "LTYPE" : "STYLE";

            foreach (DxfItem item in file.TableItems(table))
            {
                if (DxfDatabase.SameHandle(item.Handle, value))
                {
                    return table == "LTYPE"
                        ? (DxfDBObject)DxfLinetypeTableRecord.Of(item)
                        : DxfTextStyleTableRecord.Of(item);
                }
            }

            return null;
        }

        /// <summary>
        /// Collects the dimension variable overrides that differ from what an entity currently reads, checking finiteness,
        /// validity, version support and reference ownership before any override is written (without applying header SETVAR
        /// bounds to stored values, matching AutoCAD 2021's <c>Dimension</c>, <c>Leader</c> and <c>FeatureControlFrame</c>
        /// <c>SetDimstyleData</c>).
        /// </summary>
        internal static List<KeyValuePair<DxfDimVariable, object>> CollectEntityOverrides(
            DxfEntity entity,
            DxfDimStyleTableRecord style,
            Func<DxfDimVariable, object> current,
            bool allowNonResidentReference,
            string ownerNoun
        )
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            var changes = new List<KeyValuePair<DxfDimVariable, object>>();
            DxfFile file = entity.Item.File;
            bool r12 = allowNonResidentReference && !file.HasMarkers;

            // DIMTALN is a variable of a dimension alone: a leader and a tolerance write no tolerances of their own.
            IEnumerable<DxfDimVariable> variables =
                entity is DxfDimension
                    ? DxfDimVariable.All.Concat(new[] { DxfDimVariable.Alignment })
                    : DxfDimVariable.All;

            foreach (DxfDimVariable variable in variables)
            {
                object value = style.Get(variable);

                if (
                    (value == null && variable.Kind == DxfDimKind.TextStyle)
                    || (
                        (!allowNonResidentReference || entity.IsResident)
                        && !file.Supports(variable.Since)
                        && (variable.IsReference ? value == null : variable.SameValue(value, variable.Read(null)))
                    )
                    || variable.SameValue(value, current(variable))
                )
                {
                    continue;
                }

                variable.Check(value, nameof(style));

                if (entity.IsErased)
                {
                    throw new InvalidOperationException(
                        "The "
                            + entity.Item.Type
                            + " "
                            + (entity.Handle ?? string.Empty)
                            + " is erased, and is not changed."
                    );
                }

                file.Requires(variable.Since, variable.Name.ToUpperInvariant(), variable.SinceSaid);

                if (variable.IsReference && value != null)
                {
                    if (entity.IsResident)
                    {
                        Reference(file, variable, (DxfDBObject)value, r12, nameof(style));
                    }
                    else if (!allowNonResidentReference)
                    {
                        throw new ArgumentException(
                            "The "
                                + variable.Name
                                + " of a "
                                + ownerNoun
                                + " is a record of its own drawing, and the "
                                + ownerNoun
                                + " is in none.",
                            nameof(style)
                        );
                    }
                }

                changes.Add(new KeyValuePair<DxfDimVariable, object>(variable, value));
            }

            return changes;
        }

        /// <summary>Formats one validated entity override (R2000+ ACAD DSTYLE typed value) for a leader or tolerance.</summary>
        internal static DxfTypedValue FormatEntityOverride(DxfFile file, DxfDimVariable variable, object value)
        {
            string text =
                !variable.IsReference ? variable.Write(value)
                : value == null ? "0"
                : Reference(file, variable, (DxfDBObject)value, false, "style");
            return new DxfTypedValue(variable.DataCode(false), text);
        }

        /// <summary>
        /// Writes the style made in code into a file's dimension style table, and stands for its record from then on: every
        /// variable the file's version has, in AutoCAD's order, its handle as group 105.
        /// </summary>
        internal void AddTo(DxfFile file)
        {
            bool r12 = !file.Supports(1015);

            foreach (KeyValuePair<DxfDimVariable, object> value in _values)
            {
                if (value.Key.IsReference && value.Value != null)
                {
                    if (!file.Supports(value.Key.Since) || (r12 && value.Key.R12Code == 0))
                    {
                        throw new ArgumentException(
                            "A DXF of version "
                                + (file.Version ?? "R12")
                                + " has no "
                                + value.Key.Name.ToUpperInvariant()
                                + ", which came with "
                                + value.Key.SinceSaid
                                + ".",
                            "value"
                        );
                    }

                    Reference(file, value.Key, (DxfDBObject)value.Value, r12, "value");
                }
            }

            DxfItem item = file.AddTableRecord("DIMSTYLE", "AcDbDimStyleTableRecord", b =>
            {
                b.Group(2, Name);
                b.Group(70, "0");

                foreach (int code in DxfDimVariable.StyleOrder)
                {
                    // R12 names every arrow, 5, 6 and 7, each empty where there is none: AutoCAD 2021 refuses a DIMSTYLE of
                    // R12 without its 5. Those given are set below.
                    if (r12 && (code == 5 || code == 6 || code == 7))
                    {
                        b.Group(code, string.Empty);
                        continue;
                    }

                    DxfDimVariable variable = DxfDimVariable.OfCode(code, false);

                    if (
                        code == 100
                        || code == 2
                        || code == 70
                        || code == 5
                        || code == 6
                        || code == 7
                        || variable == null
                        || !file.Supports(variable.Since)
                    )
                    {
                        continue;
                    }

                    if (variable.IsReference)
                    {
                        if (!r12 && _values.TryGetValue(variable, out object target) && target != null)
                        {
                            b.Group(code, ((DxfDBObject)target).Handle);
                        }

                        continue;
                    }

                    b.Group(code, variable.Write(Get(variable)));

                    // DIMTFILLCLR, the second 70, after DIMTFILL.
                    if (code == 69)
                    {
                        DxfDimVariable fill = DxfDimVariable.Named("Dimtfillclr");
                        b.Group(70, fill.Write(Get(fill)));
                    }
                }
            });

            if (item == null)
            {
                throw new InvalidOperationException(
                    "The file has no dimension style table to add the style " + Name + " to."
                );
            }

            Dictionary<DxfDimVariable, object> values = new Dictionary<DxfDimVariable, object>(_values);
            Bind(item);
            _values.Clear();

            // The arrowheads of a file of R12, by their names (5, 6 and 7), in their places after DIMAPOST.
            if (r12)
            {
                foreach (string name in new[] { "Dimblk", "Dimblk1", "Dimblk2" })
                {
                    DxfDimVariable variable = DxfDimVariable.Named(name);

                    if (values.TryGetValue(variable, out object target) && target != null)
                    {
                        Set(variable, target);
                    }
                }
            }

            // What a record keeps in its extended data, not in a group, where it is not AutoCAD's own.
            foreach (DxfDimVariable variable in DxfDimVariable.All.Concat(new[] { DxfDimVariable.Alignment }))
            {
                if (variable.InData && file.Supports(variable.Since) && values.TryGetValue(variable, out object kept))
                {
                    Set(variable, kept);
                }
            }

            DxfDimStyleTable.ListNew(file, Name, Handle);
        }

        private static DxfDimVariable V(string name) => DxfDimVariable.Named(name);

        #endregion
    }
}
