# Fonts and text

Texts, multiline texts and fields, and the fonts they are measured by: a drawing measures its words only with the
fonts it is told where to find.

## Fonts

### Where the fonts are

A drawing reads no font unless it is told where to look. `DxfDatabase.FontSearchPath` takes folders separated by semicolons,
searched in their order as AutoCAD searches its support path, and is empty when a drawing is opened or made: empty, nothing is
read from the disk, nothing is logged, and every entity is laid out as the library lays it out without fonts. Given folders,
the SHX or TrueType font of a text style (`FileName`, `txt` read as `txt.shx`, `arial.ttf`) is read once from the first
folder that has it, and the words of the drawing are measured in it where AutoCAD 2021 needs their width, as checks F1a and
F2 measured AutoCAD doing it:

```csharp
DxfDatabase db = DxfDatabase.Open("plan.dxf");
db.FontSearchPath = @"C:\Program Files\Autodesk\AutoCAD 2021\Fonts;D:\Fonts";
var text = new DxfDBText { TextString = "ABC", Height = 4, HorizontalMode = DxfTextHorizontalMode.TextCenter, AlignmentPoint = new GeoPoint3(100, 50, 0) };
db.ModelSpace.AppendEntity(text);   // Position (94.667, 50, 0): the ink of "ABC" in txt.shx is 10.667 wide
```

- A TEXT, ATTRIB or ATTDEF justified other than left on its baseline stands where its words put it about its second point,
  worked out again when its words, second point, height, width factor, turn, justification or style are set, and when one
  made in code is added: across, by the box of its ink (from the start of the baseline to the last pen where the words end
  in a space, so that romans "A " centres on 0 to 7.429), up by the height, half of it or the font's depth below its
  baseline. An aligned text takes its height from its two points, a fitted one its width factor: "ABC" of txt.shx aligned
  on two points 30 apart is 11.25 high. The `Rotation` of an aligned or fitted text is that of the line from its first
  point to its second: points (0, 0) and (40, 10) give 14.04 degrees, 104.04 in a vertical style, 194.04 written
  backwards, and 0 where the two points are one. AutoCAD 2021 works it out so on reading a DXF, whatever the record says,
  and keeps the angle a DWG stores; so does the library, and a DWG written of a DXF holds the angle of the points. It reads
  such a text with no vertical mode, whatever its group 73 says. The
  height and the width factor AutoCAD also works out on opening a DXF need the fonts, and are left as stored until the
  text is changed. An annotative one is put so at every context. Its `GeometricExtents` are the ink of
  its words, the corners slanted by its oblique: "A" 4 high slanted 15 degrees reaches 3.738. A TEXT of a vertical SHX style
  (`IsVertical`, group 70 bit 4) applies SHX opcode 14 commands, stacks its letters downwards along their vertical pen
  advance, and slants its ink points directly when obliqued ("AB1" of txt.shx 10 high at the origin boxes from (-3.333, -40)
  to (3.333, 0), slanted 15 degrees from (-12.385, -40) to (1.547, 0), and centred on (100, 50) stands at (100, 70)),
  ignoring group 73 and justifying along local y; a fitted (72 = 5) vertical text keeps its `WidthFactor` as given (AutoCAD
  multiplies group 41 by `(apart / -bottom)^2` on each fit). Known gaps left unmeasured as before: a TrueType style forced
  vertical (AutoCAD draws its letters horizontally and justifies by the vertical rule: Arial "AB1" centred on (100, 50)
  stands at (100, 44.980)), and an MTEXT of a vertical style.
- A TEXT, ATTDEF or ATTRIB mirrored by `TransformBy` stays readable, as AutoCAD 2021's does, where the drawing's
  `FontSearchPath` measures its words: it is turned over in its own plane first, across
  its upright where its baseline mirrored and reversed reads in the half of the circle it reads in now (in the system of the
  image of its normal), through the middle of the box of its ink, else across its baseline through the middle of the ink's
  height, so that the mirror takes it to where the mirrored ink starts. "ABC" of txt.shx 3 high at (20, 40), inked 8
  wide, mirrored across x = 40 stands at (52, 40) reading along x, its normal still (0, 0, 1); across z = 0 at (28, 40) on
  the normal (0, 0, -1), its first point (-28, 40) in its system; across y = 30 at (20, 17); turned 34.4 degrees and mirrored
  across x = 40 at (53.397, 44.517) turned to 325.6. A text held by a second point is turned over the same way, its first
  point worked out from the second as above and both points carried: "ABC" centred on (30, 45), its first point (26, 45),
  across x = 40 stands at (46, 45) held at (50, 45) (AutoCAD 2021, its ink 8.445 wide: 45.555 held at 49.555); across
  y = 30 at (26, 12) held at (30, 12). A text whose two points are the ends of its baseline (aligned, fitted, or held by its
  right end) is turned over across the middle of its two points, so that its first point is the second mirrored and its second
  the first, and it needs no font: aligned on (20, 40) and (40, 48) across x = 40 it runs from (60, 40) to (40, 48), turned
  to 338.2 degrees; held by its right end at (30, 45) with its first point at (22, 45) it stands at (50, 45) held at (58, 45).
  One held by its middle (72 of 4) turned across its upright keeps its second point mirrored and its first where it stood
  from the second ((26, 43.5) held at (30, 45) becomes (46, 43.5) held at (50, 45)), as AutoCAD 2021's MIRROR leaves it
  with `MIRRTEXT` 0. An annotative
  text turns each of its contexts over so, each by the words at the height of its scale: "ABC" at 1:1 and 1:2 (3 and 6 high)
  across x = 40 stands at 52 and 44, their ink 8 and 16 wide. With no font to measure it a text still reads rightly where no
  width is needed: across its baseline, turned about the middle of its height; and across its upright where it is held by
  its ends or its middle, centred on a point, or by the right of its top, middle or bottom ("ABC" centred on (30, 45) from
  (26, 45) across x = 40 stands at (46, 45) held at (50, 45), as AutoCAD 2021 gives it). One aligned left across its
  upright, and one unmeasured in a vertical style, backwards or upside down, is mirrored in its plane, its normal turned
  over and its words backwards, as are an attribute of several lines and one of 72 of 3, 4 or 5 with a vertical mode. An MTEXT stays readable under a mirror without a font: held by its top left and
  mirrored across x = 40 it reads along its direction held by its top right, across y = 30 held by its bottom left, the
  contexts of an annotative one held by the other side too.
- A text moved by `TransformBy` (an attribute `SetAttributeFromBlock` places by its INSERT's `BlockTransform` too) that is
  scaled unlike along its two axes keeps the shape the scale makes of it, as AutoCAD 2021 gives it: its baseline's length over
  its height gives the width factor, the area its two axes span over the new baseline its height, and the new lean is that of
  its slanted upright. "ABC" 3 high, 0.7 wide and leaning 15 degrees, in a block scaled 2 along x, is 3 high, 1.4 wide and
  leans 28.2 degrees (the tangent of 15 degrees doubled); the same text with no lean is 3 high and 1.4 wide as before.
- An MTEXT gives the `ActualWidth` and `ActualHeight` of its words, plain letters and the codes `\W`, `\H`, `\T`, `\A`,
  `\L`, `\O`, `\K`, `\C` and `\~`: "ABC" of txt.shx 4 high is 10.667 wide and 4 high, "   ABC" 22.667 wide, its spaces
  before counted and those after left out, and "g" 5.333 high. Its paragraphs are laid out in lines, wrapped at its width,
  as the next list says, and its `GeometricExtents` and `Explode` follow them.
- A multileader lands a leader on the right of its words, the gap past their ink: "ABC" at (100, 50) met from (250, 0) by a
  dogleg from (120.67, 48). Words whose ink reaches below their baseline are met lower, "Ag" 2.67 below its top at the middle
  of its top line; words met on the right move to keep that landing when their height, the scale or the words change;
  mirrored words are kept readable, and those mirrored across their plane keep their left edge as they grow (check D38).
  Words given in a text style other than the multileader's are moved to where its font would meet them, as AutoCAD 2021
  moves them, so that a leader is landed by that font: "Ag" of arial.ttf 4 high given at (100, 50) to a multileader of
  txt.shx stand at (100, 49.92), a leader from the left landed at (90, 47.33).
- A locked attribute definition is taken into a flip and kept readable, its box mirrored: "L1" 5 high at (20, 60) flipped
  about x = 45 stands at (63.33, 60). A leader whose words sit above its line explodes with its hook running on to their end.

### TrueType fonts

A TrueType font (.ttf, .ttc or .otf of glyf outlines) is measured by the boxes its letters' glyf headers give, as AutoCAD 2021
measures it (check F2):

- The height of a text is the top of the font's A, not its capital height or its em: Arial's A reaches 1466 units up, so a
  text 4 high is 4/1466 of a unit to the unit, and Times New Roman's 1387, though its H stops at 1356. No pair of letters is
  kerned: "AV" is as wide as A's advance and V's.
- A TEXT is boxed from the start of its baseline, or its ink left of it, to its last pen, or its ink past it: "H" of Arial 4
  high is centred on 0 to 4.035, its advance, not on its ink from 0.447 to 3.585, and "ABC" centred on (100, 50) stands at
  (94.259, 50). Each letter is boxed from the lower of its bottom and the baseline, as high as it is, and up to the baseline
  at least: the degree sign, inked from 2.554 to 4.068, is boxed from 0 to 1.514; a space a unit of the font below the
  baseline. At its bottom a text stands on the font's `usWinDescent`. `%%c` is the font's diameter sign U+2205, else its
  U+00D8, and `%%u` and `%%o` draw no line in the box.
- An MTEXT of one line leaves the ink left of its start out: Arial "A" 4 high is 3.735 wide. A multileader met on the right
  lands at that width, "ABC" of Arial at (100, 50) from (250, 0) by a dogleg from (121.27, 47.97), its C reaching 25 units
  below the baseline. A flip mirrors the box of an attribute definition's words without the spaces at either end.
- A style that names a typeface (`DxfTextStyleTableRecord.Font`) is measured where its file is that typeface, bold and italic
  as the style says, as AutoCAD draws such a style by its typeface: arial.ttf named Arial bold is not measured, since AutoCAD
  draws it in arialbd.ttf. A collection (.ttc) is measured by the face whose typeface the
  style names (NSimSun in simsun.ttc); AutoCAD loads none of a style that names no typeface.
- A style that names no file but a typeface, or a file that is in none of the folders, is measured in the face of that
  typeface, bold and italic as it says; one of a missing file and no typeface in the family the file is named after ("Times
  New Roman.ttf"). A missing SHX file named by itself stays unmeasured.
- A TEXT takes a Chinese or Japanese letter, or a symbol, its font has not from the fonts Windows links to the font's family
  (the `SystemLink` list of the registry, read once, and Windows' own Fonts folder), as AutoCAD does: the diameter sign of
  `%%c25` aligned over 100 in Tahoma is 45.675 high. What AutoCAD draws otherwise than the linked font has it is left
  unmeasured: a letter of a scaled entry, of a linked face whose line is higher than its em, a symbol as wide as the linked
  font's em, and Korean. So is a family whose list opens with a scaled entry (Ebrima, Segoe UI Light). Where there is no
  registry, outside Windows, no fonts are linked. An MTEXT takes no linked letter.
- An MTEXT's `%%c` in a font with such a list and no U+2205 is AutoCAD's own sign, no letter of the font: of a regular face
  inked from 10 to 80 at a height of 100 and moving the pen 90, so that "%%c" in Tahoma is 70 wide and "%%c%%c" 160; a bold
  face's is 70.99 wide, an italic face's inked from 25.08 to 95.08. `\T` spreads it by its own width, the same beside every
  font: `\T2;%%c` is 145.833 wide.
- An end of a line of an MTEXT that is of Hebrew or Arabic letters in a TrueType font is taken by the pen, not by the ink of
  the letter there, as AutoCAD 2021 measures it: two alefs of Arabic in Arial 100 high are 57.844 wide, though inked from
  10.027 to 51.978, and "abc " followed by three letters of Hebrew is 469.1. Spaces after them, of their look, are counted:
  three letters of Hebrew and a space are 248.909 wide. A wrapped line is not broken after them before Latin or a number, so
  that three letters of Hebrew and " abc" stand on one line of an MTEXT of any width. A line with braces round its Hebrew and
  no code in them, or with a right-to-left mark (U+200F), can be a few units off.

### Big fonts

A style's big font (`BigFontFileName`: gbcbig.shx, chineset.shx, extfont.shx) is read from the same folders, and its letters
are drawn beside the style's SHX font as AutoCAD 2021 draws them (check F3):

- A text's letters are read in the code page AutoCAD gives the big font's name: GBK for gbcbig.shx, Big5 for chineset.shx,
  Shift-JIS for bigfont, extfont, extfont2 and @extfont2.shx, and Korean for whgtxt, whgdtxt, whtgtxt and whtmtxt.shx,
  named bare, in any case, with or without `.shx`. So 中 is gbcbig.shx's letter D6D0 and chineset.shx's A4A4. AutoCAD reads
  a big font of any other name, or one named with its folder, in no code page: its texts are measured where every letter is
  ASCII. On .NET, not .NET Framework, the code pages need `CodePagesEncodingProvider` registered, as a DXF of them does.
- A letter of two bytes the big font has is drawn from it before the style's font: Ж beside extfont.shx is its own. The
  degree, plus-minus and diameter signs stay the font's. A byte alone is the font's letter, else the big font's (the
  half-width kana of extfont.shx). A space is the big font's where it has one: extfont.shx's is 9 of 15 wide, so "A B" of
  txt.shx 4 high is 9.067 wide, not 10.667. A byte that opens a letter of two takes the next letter with it (special.shx's
  "~!"). A letter neither font has is the big font's question mark where it has one, else the font's.
- The big font's letters are as high as its height above. gbcbig.shx's is nought, read as 8, so 中 4 high is half a unit to
  the unit, and "A中B" of txt.shx and gbcbig.shx centred on (100, 50) stands at (95.211, 50). A TEXT at its bottom stands on
  the big font's depth: gbcbig.shx's 64 of 8 puts it 32 up at 4 high, whatever its letters. The shapes of an extended big font
  (extfont.shx) are stretched into the box each letter gives them, and a whole circle of a big font is not drawn
  (chineset.shx's full stop is its dot alone).
- A TEXT of txt.shx and gbcbig.shx "中A" is boxed from 0, not from 中's ink at 0.529: the first letter of the font after letters
  of the big font, where it puts its pen down before it moves, is inked where they began. An MTEXT is not boxed so, and
  leaves ink left of its start out (whgdtxt.shx's "한국어" 4 high is 14.083 wide, though inked from -0.208).

Not measured beside a big font: a font of shapes (times.shx beside gbcbig.shx), a letter of a shape the big font draws from the
style's font (special.shx's), a multibyte code (`\M+`), which AutoCAD draws by its two bytes whatever its code page, and in an
MTEXT a letter neither font has and the ideographic space, which AutoCAD draws from other fonts or spaces otherwise. A TrueType
style's big font is not drawn at all. Of AutoCAD 2021's ten Chinese, Japanese and Korean big fonts read in place, 6 910 of 6 910
letters are boxed as AutoCAD boxes them, and 158 of 158 letters with whole circles. Of the TEXTs of checks F3 and F1a in styles
with a big font, 15 382 measured give AutoCAD's place and box and 68 do not: 64 that the font gives without a big font too
(isocp.shx's stand-in for a letter it has not, romans.shx's Ą, txt.shx's "i" aligned on two points) and 4 of an ideographic
space alone aligned on two points.

### Multiline text laid out

An MTEXT of several lines is laid out as AutoCAD 2021 lays it out (check F4), in any of the fonts above:

- A paragraph (`\P`) begins a line, and where the MTEXT has a width its words wrap at it. A line breaks after the spaces
  between words, which stay at the end of the line they break, and before or after a Chinese, Japanese or Korean letter,
  but not before a sign a line does not begin with (，。、；：？！．, the closing brackets and quotes, …, ・, ー, 々) nor
  after an opening bracket, which take the letter next to them along. A word moves down where the line would reach the
  width, the line measured from its start to where the pen stands at that word and that word's own ink: "H H t" of
  romans.shx 4 high is inked 17.524 wide but fits a width of 17.91 and not of 17.9. A word longer than the width stays
  whole on a line of its own, and the MTEXT is then wider than its width. Spaces before the first word are a word of their
  own: "  ABC DEF  GHI" of txt.shx 15 wide begins with a line of its two spaces. An empty paragraph at the end is no line,
  but a second one is: "ABC\P" is 4 high and "ABC\P\P" 10.667.
- Spaced at least (`LineSpacingStyle` `AtLeast`), the first baseline stands the first line's height, or the top of its ink
  where that is higher, below the top; the top of each line after it stands the factor (`LineSpacingFactor`) times the top
  of the line before, a third of that line's height and a third of the MTEXT's `TextHeight` below the top of the line
  before. Lines of one height 4 are 6.667 apart, as 5/3 of the height says; "ABC\P{\H3x;g}\PDEF" of txt.shx 4 high has its
  baselines 14.667 and 9.333 apart and is 28 high, the last line's ink below its baseline counted. Spaced exactly, the
  baselines stand the `TextHeight` below the top and the factor times 5/3 of it apart, and the MTEXT is its height, that
  spacing for each line after the first and a third of its height high, whatever its letters: "ABC\PDE" 4 high is 12 high.
- The `ActualWidth` is that of the widest line. The `GeometricExtents` are the box as wide as the width, or the
  `ActualWidth` where it has none, and `ActualHeight` high, held by the attachment at the location: "ABC\PDE" 41 wide held
  at its middle centre at (10, 20) is boxed from (-10.5, 14.667) to (30.5, 25.333). Each line stands on its own at the left
  of the box, centred on the location or ending at it, as the attachment says, its ink at that edge.
- `Explode` gives a TEXT for each run of letters of one height, width, spread, hold, line and colour of each line, held at
  its left where the pen stands at the run, as AutoCAD 2021 explodes the MTEXT: "A\H2x;B\H0.5x;C\PDEF" of txt.shx 4 high
  at (10, 20) gives A at (10, 12), B 8 high at (14, 12), C at (22, 12) and DEF at (10, 4). Letters held at the middle or
  top of a line of taller ones (`\A1;`, `\A2;`) stand up by half the difference or all of it, a line under, over or
  through them is written `%%U`, `%%O` or `%%K`, and a run of spaces between runs is a TEXT of its own; a colour within the
  words splits the runs but `Explode` does not give it to the TEXTs. A drawing of R12 is given the same TEXTs, and saved as R12
  each TEXT, and the LINEs of a stack's bar and of letters struck through, has the colour of its run as its group 62, as AutoCAD 2021
  writes it: `\C3;` the index 3, `\c16711680;` (the number read with its lowest byte the red, here blue) the index nearest it, 5, `\C0;`
  BYBLOCK, a colour twice in a row one run, and the letters after a closing brace those of the MTEXT's own colour.
- A line under letters (`\L`) reaches a fifth of their height below the baseline and one over them (`\O`) a fifth above
  their height: "\LABC\l DEF" 4 high is 4.8 high. A spread (`\T1.5;`) lengthens each move of the pen after a letter; a
  TrueType font's spread is not measured, AutoCAD spreading it otherwise than its advances say.

Not laid out: slanted letters (`\Q`), which AutoCAD boxes otherwise in an MTEXT than in a TEXT, other fonts (`\f`, `\F`),
stacks (`\S`), indents and tabs (`\p`), columns, and of a TrueType font a change of width or height after the first
letter; their MTEXTs keep groups 42 and 43 and explode a TEXT a paragraph, as with no fonts. A multileader is landed by
its words of one line only. Of 14 750 MTEXTs AutoCAD 2021 measured in five rounds, 14 234 are laid out, and 14 082 of
them give AutoCAD's sizes, extents and every exploded TEXT; the most of the others explode with %% codes, where AutoCAD's
own TEXTs do not follow its lines, or are of isocp.shx, whose heights are up to 0.01 off as they were for a line.

### Measuring in a scope

Setting `FontSearchPath` reads the fonts anew, so that a code page registered since is picked up. Code that measures many
texts one after another, setting the path before each and putting it back after, reads the font file once a text: some
0.12 ms for an SHX font. `BorrowFonts` sets the path for as long as the scope it returns lives, and reads each font of a
path once for the life of the drawing, however many scopes borrow it; disposing the scope puts back the path and the fonts
the drawing had, and scopes nest:

```csharp
foreach (DxfDBText text in texts)
{
    using (db.BorrowFonts(@"C:\Program Files\Autodesk\AutoCAD 2021\Fonts"))
    {
        box = text.GeometricExtents;   // the same box, to the bit, as with FontSearchPath set
    }
}
```

A style that names a family with no extension ("Tahoma", "arial") and finds no SHX file of the name is measured in the
family, as AutoCAD 2021 draws it.

The set is kept by the drawing under the path as it is spelled. A font file that changes on disk, or a code page registered
after the set was first used, is not seen again by a borrow of that path: set `FontSearchPath` itself to read the fonts
anew. Measuring the `GeometricExtents` of 2 000 TEXTs this way took 9.6 ms where setting and clearing the path round each
took 102 ms (.NET Framework 4.8; 4.9 ms against 87 ms on .NET 10).

### Results and machines

The results follow the fonts supplied, so they differ between machines and between versions of a font, as AutoCAD's drawings
do. Fonts of shapes are not measured, nor the lines of `%%u`, `%%o` and `%%k` of an SHX font
and of `%%k` of a TrueType one; nor TrueType fonts of CFF outlines or of symbols (Symbol, Wingdings, some of whose letters
AutoCAD draws from other fonts; but the TCVN fonts, .VnTimeH, whose subtable of symbols holds the codes themselves, are), a
letter a TrueType font has not and no linked font gives (but U+00B7, drawn by the font's U+2219), and in an MTEXT a change
of width or height after its first letter; their entities stay as they are without fonts. A font in none of the folders is
said once at Debug in the log, and a file that is found but is no font, or cannot be read, once at Warn; nothing throws. No
other folder is looked in for a style's font, not the Fonts folder of Windows, and AutoCAD's FONTALT, which a drawing does
not say, puts in no font.

## Text

### TEXT

A TEXT is a [`DxfDBText`](xref:GeometryHelper.Dxf.DxfDBText) (`TextString`, `Position`, `AlignmentPoint`, `Height`, `Rotation`, `WidthFactor`, `Oblique`,
`HorizontalMode`, `VerticalMode`, `IsMirroredInX` and the rest of AutoCAD's) and an MTEXT a [`DxfMText`](xref:GeometryHelper.Dxf.DxfMText) (`Contents` with
its codes, `Text` without them, `Location`, `TextHeight`, `Width`, `Attachment`). `Contents` reads a letter written as its
escape as the letter, as AutoCAD 2021 reads it in a drawing of any version, where a drawing of R2004 or older writes so
each letter the code page has not: `a\U+0110b` is aĐb, and `\U+D83D\U+DE00`, the escapes of the two halves of a letter
beyond U+FFFF, is that letter, U+1F600. Every escape of four digits is read so, before the formatting, `\u+0110` too, so
that `\\U+0110` is a backslash and Đ, `\U+0041` an A and `\U+005CP` a new paragraph, as AutoCAD reads them; only
`\U+0000` and an escape of fewer digits are kept as written. A multibyte code, `\M+`, the number of a code page (1 Shift-JIS,
2 Big5, 3 Wansung, 4 Johab, 5 GB 2312) and two bytes in four digits, is read as AutoCAD 2021 reads it, in every text and
name: `\M+182A0` is the Japanese letter あ, `\M+10041` an A and `\M+1A400`, a letter alone and nought, that letter,
U+FF64; one whose two bytes are letters alone, as `\M+1A4A1`, one with a byte that is no letter of the page (a letter of
private use alone, as FF in Shift-JIS, counted as none), and one of a code page the runtime has not (.NET without
CodePagesEncodingProvider) are kept as written. AutoCAD gives each code of bytes that are no letter a letter of its own,
U+E800 and on, in the order it meets them in all it has read since it started, `\M+1FFFF` U+E800 in one session and
U+E809 in another, so the library cannot give the same and keeps the code. A caret and the character after it are read
before the escapes, as AutoCAD reads them in every text: `^J` a line feed, `^I` a tab, `^` and a space a caret, any other
the character 64 below it (`^a` an exclamation mark, `^4` U+FFF4), and `^@` ends the words, so `x^Iy^@z` is x, a tab and
y. A TEXT's and an attribute's `TextString`, a dimension's
`DimensionText`, a MULTILEADER's words and a table cell's `TextString` and `Value` read them the same way. `Text` leaves
`\U+0000` out, a backslash before it with it, and reads a code kept as written whose first byte is a letter alone as that
letter, U+FF64 of `\M+1A4A1`, as AutoCAD's `Text` does. Set, a caret is written `^` and a space and a tab `^I`, as
AutoCAD writes them, so `\S1^2;` is written `\S1^ 2;` and `m^2` reads back as m^2; the letters
are written as they are from R2007 on, but one beyond U+FFFF written as the escapes of its halves, and as escapes before,
as `TextString` writes those of a TEXT. Words that hold the seven characters `\U+0110` themselves cannot be kept in any
DXF: every reader reads them as Đ, and AutoCAD's own writer writes them as they are too. `LineSpaceDistance` is the spacing factor
times single spacing, 5/3 of the letters' height: 5 for letters 3 high. `SetAttachmentMovingLocation` holds the MTEXT by
another of its points where it stands, by its width and the height of its words (43): the MTEXT 40 wide at (20, 40, 0) held at
its top centre stands at (40, 40, 0). `ShowBorders` draws its text frame, and `BackgroundTransparency` is a
[`DxfTransparency`](xref:GeometryHelper.Dxf.DxfTransparency). `BackgroundFill` or `UseBackgroundColor` turned on writes the background's colour (63) and scale (45)
where the MTEXT has none, BYLAYER and 1.5, and from R2007 its transparency (441) by layer: AutoCAD 2021 refuses the whole
file over an MTEXT whose background is on without a 63 and a 45. It discards it as well over those groups with the
background off, so `BackgroundFill` set off takes them out; a colour, a scale or a transparency set on an MTEXT with no
background turns `BackgroundFill` on, as AutoCAD does. In a drawing of R2000 the mask is kept in the extended data of ACAD, and
an MTEXT that had none is given one there, as AutoCAD 2021 gives it. The frame is held as each version holds it, flag 16 of group 90
from R2013 on and the extended data of ACAD before R2018, and an MTEXT takes that form as it is saved, appended,
cloned, inserted or bound into a drawing; `ShowBorders` reads and sets it in any. Releases of AutoCAD older than 2016
draw no frame for one the library sets. A drawing before R2018 that AutoCAD saved also holds the frame as an LWPOLYLINE
of its own, named by a 1005 of the frame's extended data: AutoCAD erases it as it reads the drawing and draws one frame,
so a program that draws the frame itself leaves that polyline out. A text's, an attribute's and an MTEXT's style is set by its name, `TextStyleName`, written as the
drawing's table names it, letters of either case the same, or as its record, `TextStyle` (AutoCAD's `TextStyleId`):
`text.TextStyle = db.TextStyleTable["GH_TXT"]` writes `7 GH_TXT`. A style the drawing has not, or a record of another
drawing, is refused. A TEXT, MTEXT, ATTRIB or ATTDEF of a file that names no style (no group 7) is of the first style of
the STYLE table, as AutoCAD 2021 reads it, and of Standard in a file of R12. A save writes a text not edited as it was
read, with no style named in it; one edited, copied or saved in another version or as a DWG names its style. A
dimension style with no 340 is of Standard. A style given a TrueType file (`FileName = "times.ttf"`) takes that file's
typeface, as AutoCAD names it, where the drawing's `FontSearchPath` finds the file. A text, an MTEXT or an attribute made in code takes any style name, and is refused when it is added to a
drawing that has no style of that name, by `AppendEntity`, by `AppendAttribute`, or as an INSERT's attribute when the INSERT is
appended; a copy of a drawing that has the style brings it instead. In a drawing of R12 an MTEXT of a style the drawing has not
is refused before it would become TEXTs.

### How a text is held

A TEXT, an attribute definition or an attribute not aligned left on its baseline is held by its `AlignmentPoint`, the
origin where its record gives none, and always writes it, as AutoCAD 2021 wrote `11 0 21 0 31 0` for the TEXT it made
centred on its middle with no alignment point given (check D30): `Justify`, `HorizontalMode` and `VerticalMode` give the
origin to a text of none, and `AlignmentPoint` set to the origin writes it. Moved or placed, such a text carries its
alignment point, the origin among them: an attribute definition centred on (0, 0) gives the attribute
`SetAttributeFromBlock` fills for an INSERT at (6000, 1000) the alignment point (6000, 1000), where the library wrote none
and AutoCAD put the attribute at the world's origin.

### Columns of an MTEXT

An MTEXT is set in columns as AutoCAD sets one: `SetStaticColumns(12.5, 2.5, 3)` is three columns 12.5 wide with gutters of
2.5, 42.5 across, the MTEXT's group 41 (and 40 of its embedded object) made 42.5 from R2018 and 12.5, the width of a
column, before it, as AutoCAD 2021 wrote two columns 50 wide with a gutter of 10 as 110 in R2018 and 50 in R2000, and so
do `SetDynamicColumns`, `ColumnCount`, `ColumnWidth` and `ColumnGutterWidth`, over the columns the MTEXT counts (AutoCAD
counts dynamic columns as it lays the words out, which the library does not); an MTEXT copied from one form to the other
takes the other width. `Width` is 42.5 in either form, as AutoCAD 2021 reads an MTEXT in columns before R2018 as wide as
all its columns with their gutters, though its 41 holds a column's: its own 09-a of R2000, 41 50 on each, gave 110 for two
static columns, 770 for thirteen dynamic ones and 170 for three of their own heights; one of no columns wraps at its 41.
`Width` set on an MTEXT in columns before R2018 leaves it as it is, as AutoCAD 2021 saves one: given the width 80, its two
static columns of R2000 and of R2007 read 80 until they were saved, and were saved with 41 50 and their columns as they
were, 110 wide when opened again; the library's drawing is its file, so it reads 110 straight away, and the columns are
given their widths by `ColumnWidth`, `ColumnGutterWidth` and `ColumnCount`. Before R2018 `ACAD_MTEXT_DEFINED_HEIGHT` is written where the height is above nought, the first
column's for columns of their own heights and each later column's on its own MTEXT, as AutoCAD 2021 writes it, and none
for a height of nought; `SetDynamicColumns`, `SetColumnHeight` and the column properties (`ColumnType`, `ColumnCount`,
`ColumnWidth`, `ColumnGutterWidth`, `ColumnAutoHeight`, `ColumnFlowReversed`) the rest, written in its embedded object from
R2018 and in the extended data of ACAD before (`ACAD_MTEXT_COLUMN_INFO`, `ACAD_MTEXT_DEFINED_HEIGHT`), as AutoCAD and ezdxf
write them. Before R2018 the columns after the first are MTEXTs of their own, linked to the first (`ACAD_MTEXT_COLUMNS`),
which carries them: moved, turned, given a new normal, letter height or box height, or erased, it takes them with it, while
its `Contents` holds its own column's words alone. They are part of that MTEXT, as AutoCAD's database has them: a block walks
and counts the main MTEXT alone, so that moving every MTEXT of model space moves each column once; an MTEXT that lists its
own handle among its columns is walked still. A copy of the first holds the words of them all and links to none, so no two
MTEXTs claim the same columns; and `Height`, before R2007, is the height of the columns in the extended data of ACAD, 30 for
ezdxf's three static columns 30 high, and the first column's for dynamic columns of their own heights, 15 for AutoCAD's
columns 15, 25 and 0 high, as AutoCAD 2021 read them; from R2007 such columns with no group 46 are of no height, as it read
the library's. Before R2007, which brought columns, the column data are columns only with those linked
MTEXTs: AutoCAD 2021 read three MTEXTs of R2000 given the column data alone as of no columns, each 50 wide, the one of a
defined height of 15 that high, and so does the library, which refuses direct column setters (`SetStaticColumns`,
`SetDynamicColumns`, `ColumnType`) on an unlinked pre-R2007 MTEXT. When saving an R2018 drawing down to R2000–R2013
(`DxfDatabase.Save`), the version converter converts R2018 embedded columns (`101`) to `ACAD_MTEXT_COLUMN_INFO`, lowers
group `41` to a single column width, splits overflowing columns into linked sibling MTEXTs (`ACAD_MTEXT_COLUMNS`,
keeping an `ACAD_MTEXT_COLUMNS` marker on unsplit static sets below R2007 so GeometryHelper reads them back as static
columns), and below R2007 preserves positive height in `ACAD_MTEXT_DEFINED_HEIGHT` and lists primary column MTEXTs in
`ACDB_RECOMPOSE_DATA` so AutoCAD 2021 recomposes them on open. The down-save content split counts paragraphs (`\P`/`^J`
and explicit `\N`), not wrapped lines, so it is approximate; AutoCAD reflows the text on open. Upgrading back to R2018
rejoins the siblings and writes embedded group `42` (total width) and an estimated group `43` (actual height, counting
paragraphs when no existing `43` is present; AutoCAD recomputes `43` on open). On an R2018 MTEXT in
dynamic columns of auto height, setting `Width` writes group `41` and recounts `ColumnCount`, keeping the embedded
object's `40`, `42` and `72` in step.

### Fields

The words of a text can hold fields, kept as AutoCAD keeps them: a [`DxfField`](xref:GeometryHelper.Dxf.DxfField), AutoCAD's `Field`, is a FIELD the object's
extension dictionary names in its dictionary ACAD_FIELD under the property TEXT. `GetField()` gives the field of an object's
words, `GetField(propertyName)` that of another property, and `SetField(new DxfField("Drawn %<\AcVar Date>%", true))` gives
a TEXT, an MTEXT, an attribute or a dimension one, from R2004 on, written in the groups the DXF reference gives a FIELD: the
text field (`_text`) of the code `Drawn %<\_FldIdx 0>%` and its child of AcVar, each owned by what names it, marked not
evaluated, and the class FIELD listed. The layout is the one AutoCAD 2021 writes for a field it has not evaluated, group for
group (checked by AutoCAD 2021 reading and saving the fields the presenter wrote in a DXF and a DWG of R2004, R2007 and R2018):
the text field in the state 5 with the checksum of the words the text has (`ACFD_FIELDTEXT_CHECKSUM`, each letter's code times
its place from one: 7540 for "Drawn 17/11/2026"), each field in the state 37 shown as `####`, the date to be evaluated on demand
only (91 of 32) and every other field in every context (91 of 63); codes longer than 250 characters are split into 250-character group `3` chunks before the final group `2` chunk, dotted evaluator names such as `AcObjProp.16.2` are kept whole, and the fields written are listed in the drawing's list of fields
(ACAD_FIELDLIST of the root dictionary), made where the drawing has none. `GetStringValue()` reads the value AutoCAD kept
(302, else 1) and the words a field shows are its 301. A field made of an object's property, `%<\AcObjProp Object(%<\_ObjId 2130>%).Area>%`, names no
object here and cannot be evaluated. A field or one it holds already given to an object is refused. The words of the text are not changed; the library does not evaluate a field, and AutoCAD writes its value into
them when it next evaluates its fields. Saved as a DXF of R2000 or R2004, each field is written in the layout AutoCAD 2021 reads there, its values their type
and value alone and the format of its own in a 4 before its options; in the layout of R2007, AutoCAD read no field of
such a file, and opened it with no error. `RemoveField()` takes a field out with its children, out of the drawing's
ACAD_FIELDLIST too where it has one, and ACAD_FIELD with it once it is empty. `GetTextWithFieldCodes()` of a TEXT and
`GetMTextWithFieldCodes()` of an MTEXT give the words with the codes of their
fields in their places, `Drawn %<\AcVar Date \f "dd/MM/yyyy">%`, and `ConvertFieldToText()` makes the fields words, keeping
what AutoCAD last showed. A dimension's `FieldFromMText` and `FieldToMText` copy the field of its text from and to an MTEXT of
its own drawing, every group of it kept and a field two others name copied once, and `RemoveTextField` takes it out. A field's
`GetChildren()` gives its children in the order of its 360s, null in the place of a handle that names no FIELD, so that each
keeps the index of its placeholder `%<\_FldIdx n>%`.

### Annotative texts

An object can be annotative, which AutoCAD draws at the size its scale gives it on the sheet. The drawing's list of scales
is `db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")`, AutoCAD's `ObjectContextCollection`: each a
[`DxfAnnotationScale`](xref:GeometryHelper.Dxf.DxfAnnotationScale), a SCALE of ACAD_SCALELIST with its `Name`, `PaperUnits` and `DrawingUnits`, so that 1:50 is 1 to 50 and
its `Scale` 0.02, in the order of the dictionary; `CurrentContext` is the one `Cannoscale` names, and renaming it renames
CANNOSCALE, refused before anything is written where the drawing cannot write that variable.
`AddContext(new DxfAnnotationScale { Name = "1:100", PaperUnits = 1, DrawingUnits = 100 })` adds a scale under the entry
name AutoCAD 2021 gives one, `*A1`, `*A2` and on, one more than the highest the list has or was given while the drawing is
open, so that a number taken out is not given again (AutoCAD's own scales, named A0 to B6, are read as they are), the list
made where a drawing of R2007 or later has none, and a scale of as many units of the paper as of the drawing made the unit
scale where the list has none; `RemoveContext("1:100")` takes it out, refused for
the unit scale, the current scale and a scale an object points at. `Annotative` reads the extended data AcadAnnotative of a
TEXT, an MTEXT, an attribute, a dimension, a leader, a multileader (or its own 293), a tolerance, a hatch, a style or a block,
an INSERT reading its block's, a multileader style its group 296, and gives `NotApplicable` for a line. Set true, it makes
a text style or a dimension style annotative by that data alone, and a multileader style by 1 in its group 296 with no
extended data, as AutoCAD 2021 writes the style it makes annotative; a block annotative by that data too (set false is
refused, the INSERTs of it keeping contexts of its scales); an INSERT is annotative as its block is, and is refused.
A LEADER set true is made annotative as AutoCAD 2021's `setpropertyvalue` makes it: a context holding its vertices, and
the sizes on the sheet in its overrides, DIMSCALE nought and DIMASZ and DIMTXT what they were times DIMSCALE over the
scale (0.03 and 0.015 at 1:50 for 0.5 and 0.25 at a DIMSCALE of 3); `AddContext` gives another scale the same points,
`TransformBy` carries every context, and a vertex changed is changed in the default one. Its annotation stays as it is.
Set false, it takes the DIMSCALE of its default scale and keeps its sizes.
A TEXT, an MTEXT, an attribute definition, a hatch or a multileader set true is made annotative as AutoCAD 2021 makes it
(each record checked on a drawing AutoCAD wrote, the library's drawings audited by it with no error and read back to the same
scales): its extended data (a multileader its group 293 instead), an extension dictionary with AcDbContextDataManager and
ACDB_ANNOTATIONSCALES, and in it the default context, the entry `*A1` (290 of 1), of the scale CANNOSCALE names, or 1:1 in paper
space. That extension dictionary names the object as its owner (330) and has no `{ACAD_REACTORS`, as AutoCAD 2021 writes
the one of a TEXT, an MTEXT, an INSERT or a HATCH made annotative or copied (the copy of an annotative text appended to a
drawing gets one of its own so, and so does every extension dictionary `CreateExtensionDictionary()` makes); the dictionaries inside it have it as owner and reactor. The copy of an annotative hatch that COPY, MIRROR, ROTATE or SCALE makes, and the hatch itself moved in place (MOVE, ROTATE, SCALE, MIRROR, or `TransformBy`, a move by nought too), holds one more dictionary in AcDbContextDataManager, before ACDB_ANNOTATIONSCALES, as AutoCAD 2021 writes it: ACDB_ANNOTATIONSCALE_VIEW_COLLECTION, with one ACDB_HATCHVIEWCONTEXTDATA_CLASS under the name of the default context (`*A1`), a hatch's second scale having none. It is the default context as it stood before the move, with the direction of the pattern (10, 20, 30) nought, and the subclass AcDbHatchViewContextData after it (a 330 of nought, the normal 0, 0, 1, a 51 and a 290 of nought); a hatch moved again has the one of the place it stood last, and the copy of a hatch that holds one is given a clone of it, so a hatch moved by (100, 0) and copied has the view of its first place in its copy. The contexts of the scales move with the hatch, as AutoCAD 2021 moves them: the base point of each pattern line (43, 44) by the move (43 of 100 for a copy 100 along x), its angle (53) turned and its offset (45, 46) and dashes turned and scaled as the lines of the record are, and the direction of the pattern (10, 20, 30) carried by the transformation, as a vector of the world, and made of unit length: a user pattern at 30 degrees, lines 2 apart, offset (-1, 1.732), turned 30 degrees holds 53 of 60, the offset (-1.732, 1) (3.464 and 2 at 1:2) and the direction (0.5, 0.866); turned 90 degrees the sign of the second offset flips; scaled 2 the offsets double. The direction is left as it was where the transformation takes the x and y axes of the hatch's own system (those of its normal) straight to those of the new normal's, as AutoCAD 2021 leaves it (probed on 11 annotative hatches of 6 planes, 463 cases): a hatch of normal (0, 1, 0), (1, 2, 3) or any but the drawing's turned about z, one of the plane of the drawing turned 40 degrees about x, and a move or a scaling, keep (-0.866, 0, 0.5) or (0.866, 0.5, 0); a hatch of the plane of the drawing turned 40 degrees about z, or any hatch about its own normal, has it turned with the hatch (0.866, 0.5, 0) becoming (0.342, 0.940, 0), and a mirror reflects it. A hatch mirrored keeps its normal, as AutoCAD 2021 keeps it, and has its loops and seed points reflected in its plane (an arc runs the other way round, its angles in the file moved on by the angle the mirror gives the x axis: an arc of 0 to 180 across a vertical line is written clockwise, -180 to 0; a bulge changes its sign; the major axis of an ellipse is reflected), and the direction of the pattern of each context too, (0.866, 0.5) across a line at 45 degrees being (0.5, 0.866). The lines of the pattern, in the record and in the contexts, stay as they were under MIRRHATCH 0, the default, and are reflected under 1 (a line at 30 degrees across one at 56.31 is written at 82.62, its base and offset reflected, its pattern angle (52) as it was); `TransformBy(transform)` leaves them, as AutoCAD's own TransformBy does under MIRRHATCH 0, and `TransformBy(transform, true)` reflects them, as MIRRHATCH 1 does. A mirror across the plane of the hatch turns the normal over, as AutoCAD takes the image of the normal, and writes the loops in the system of the new normal (the loop at (42, 50) of a hatch at z = 0 across the plane z = 5 is written at (-42, 50), its elevation -10). ROTATE takes its angle from nought up to a whole turn first, as AutoCAD does, so that a turn of 360 degrees touches nothing and the line of a pattern at 30 degrees turned -30 is written at 360, not 0. The angle of a gradient (460) is left as it is by every turn and mirror, as AutoCAD leaves it. The pattern scale (41) is left as it was by a mirror, scaled by it or not, as AutoCAD leaves it: a mirror scaled by 2 keeps 2, where a scaling of 2 alone makes 4. A hatch of normal (0, 0, -1) turned about x by exactly half a circle in its plane has its pattern angle (52) written turned by -180 where its new normal points down, as AutoCAD writes it: 30 becomes -150 under a turn of 300 degrees and 210 under one of 200. A hatch made annotative on a normal other than (0, 0, 1) holds the direction of the pattern of its context (10, 20, 30) as a vector of the world, as AutoCAD's -HATCH writes it: a normal (0, -1, 0) and a pattern at 30 degrees give (0.866, 0, 0.5), not (0.866, 0.5, 0). -OBJECTSCALE Add writes the view context of a hatch from its default context as it stands, as a move does, replacing the one it has: a hatch moved by (100, 50) and given 1:2 holds 43 of 100 and 44 of 50 in its view, the context of 1:2 twice that. A text 2.5 high made annotative at 1:1 holds the context `70 0, 50 0, 10 10, 20 10, 11 0, 21 0` of the scale 1:1; its
record is kept, which holds the size at the default's scale, so that a text made at 1:50 is 125 high for 2.5 on the sheet. A
hatch has the lines of its pattern multiplied by 1 over the scale, as AutoCAD 2021 does when it makes one annotative at 1:50
(the offset 0.0884 of a line becomes 4.42), and its context holds them with 40 of 50, the direction of the pattern (10, 20, 30
the cosine and sine of its angle) and its loops (90 of their number, then each loop's type and a 290 of 1). A dimension, a
tolerance and an attribute of an INSERT are refused by `Annotative = True`, since AutoCAD lays out a picture of a
dimension at each scale and the library draws none; the presenter lays it out with its own builders (see "Annotative objects" in
the presenter guide).
`Annotative = False` takes a TEXT, a definition or an MTEXT out of annotation keeping what AutoCAD 2021 keeps: what it
shows at the scale CANNOSCALE names (1:1 in paper space), where it holds that scale, else at its default one. A text 2.5
high of 1:1 and 1:2, taken out while CANNOSCALE is 1:2, stands where its 1:2 context has it, 5 high; an MTEXT in columns
has the widths of that scale. The same holds for a LEADER (its vertices, and a DIMSCALE of 2 at 1:2), a multileader (its
context data, and the scale CANNOSCALE names as its own, held or not), a dimension (the picture, the words and the
points of that scale, and its DIMSCALE) and a HATCH (the lines of its pattern).
`AddContext(scale)` shows the object at another scale, as AutoCAD's `ObjectContexts.AddContext` (OBJECTSCALE, Add): a context
named one more than the highest number the object holds, not the default (290 of 0), made from the default's. A TEXT or
attribute definition keeps its point and angle; an MTEXT has its width, its box and its words' size (40, 41, 42, 43)
multiplied by the default's scale over the new one's, a width of 40 at 1:1 becoming 2000 at 1:50; a hatch has its lines
multiplied so and 40 of 1 over the scale; an INSERT its three factors, 1 at 1:1 becoming 50 at 1:50 and 100 at 1:100, and each
attribute of it that holds contexts one of its own, its point moved out from the INSERT's by the same factor (300, 1003 of an
INSERT at (300, 1000) becomes (300, 1150) at 1:50). An INSERT that holds no context, shown at 1:1 by its block, is given the scale as
its one context, the default, with its factors divided by the scale, as AutoCAD 2021 did. A multileader of any number of leaders
holding text or a block is laid out again, as AutoCAD 2021 lays it out (probed on the style Annotative): the scale (40) is 1 over
the new one, the sizes (the text height 41, the arrowhead 140, the landing gap 145, the dogleg length) are multiplied by the
default's scale over the new one's, and the leader's lines stay. With one leader the landing stays, the base of the content is
the landing moved out by the new dogleg and the words stand the old offset, multiplied, from it: text 0.2 high at 1:50 with a
dogleg of 0.36 and a gap of 4.5 is 0.4 high at 1:100 with a dogleg of 0.72 and a gap of 9, the words 9.72 right of a landing at
(100, 100); words to the left of their leader stand the gap, multiplied, back from the dogleg's end, the base the old offset
from them. With a leader on each side of the words (the second leader AutoCAD adds for an arrowhead on the other side) the base
stays and each landing moves, the dogleg's end at the old offset from the base multiplied: a base at (118, 550) with a landing
at (100, 550) has it at (82, 550) at 1:100, and the landing of the leader on the other side 36 on from the far end of the doubled
words. A block's scale (16) and the diagonal of its matrix (47) are multiplied, its place (15) kept at the multiplied offset
from the base and the translation of the matrix left as it was. Two leaders, or more, hold the base whichever sides they are on (probed
with two on one side and with four, two on each side: a base of (168, 150) stays at 1:100 and the landings left of the words go from
150 to 132). A dimension and the other kinds
are refused a second scale (`NotSupportedException`), AutoCAD laying them out again at each scale. `GetContexts()`
lists the scales an object is shown at, as AutoCAD's `ObjectContexts.GetContexts`, the default first. `HasContext`
reads an object's contexts, of any kind, under ACDB_ANNOTATIONSCALES of AcDbContextDataManager of its extension dictionary, by
the scale each points at (its 340), and none of an object never annotative, as a LINE or a CIRCLE handed a TEXT's contexts by
`HandOverTo`, which keeps them, as AutoCAD 2021 reads it; `RemoveContext` erases one, the last refused, and where it is the default the next in the order of the dictionary becomes it and
the record is rewritten from that context, as AutoCAD 2021 rewrites it: a TEXT 125 high at 1:50 with 1:100 beside it is 250 high
once 1:50 is deleted, an MTEXT is as high and as wide as the context of 1:100 says, a hatch has its lines, an INSERT its factors,
a dimension its block and the middle of its words and a multileader its context data. The next entry is named as AutoCAD names it
within a session, one more than the highest number the dictionary has held (after `*A2` was deleted, `*A3`), not saved. `Annotative =
DxfAnnotativeStates.False` erases them all with the data. `PaperOrientation` reads whether an annotative object keeps the way
up of the sheet from the extended data AcadAnnoPO, a reading of AutoCAD's that is not yet checked either.

`DxfHatch.PatternDefinitionsScale` says of which scale the lines of an annotative hatch are: AutoCAD 2021 writes to a DXF
the lines of the scale of CANNOSCALE, so a hatch made at 1:2 and saved at 1:10 holds the lines of 1:10, five times as far
apart, while its default scale is still 1:2.

An annotative TEXT, attribute or attribute definition that has contexts is read where AutoCAD 2021 shows it once it has
read the drawing: at its context of the scale 1:1, else at its default context, whatever CANNOSCALE says. Its `Position`,
`AlignmentPoint` and `Rotation` are that context's, at the elevation of its record, and its `Height` the record's (which
holds the height at the default scale) times the default's scale over 1:1's: the attribute ATT_DVSUP of AutoCAD's sample
Mechanical - Metric, whose record says (0.678, 265.33) and whose context of 1:1 says (-6.151, 265.33), stands at
(-6.151, 265.33), and a text 3 high in a record whose default is 1:2 is 1.5 high. Setting one of those writes the context
it is read at, and its record too where that context is the default; `SetAttributeFromBlock` places the attribute so;
`TransformBy`, of the text or of the INSERT that holds the attribute, and so a dynamic property that moves the attribute,
carries every context with the record, each its point, its angle and, where the text is not aligned left on its baseline,
its second point. Its `HorizontalMode`, and so its `Justify`, is that of the context's 70 where the context holds one.

An annotative MTEXT is read so too: its `Location` is its context's 11, its `Direction` and `Rotation` its context's 10,
its `Width` its context's 40, its `Height` (the box) its context's 41 and its `Attachment` its context's 70, each that
context's own at its scale, not the record's scaled, and its `TextHeight` the record's times the default's scale over
1:1's. An MTEXT whose record says (10, 40), 40 wide, and whose context of 1:1 says (14, 44) turned 30 degrees, 30 wide and
held by its middle, reads so, and 1.25 high where its record is 2.5 at the default 1:2. Set, each writes its context, and
the record where the context is the default, the text height at the default's scale; `TransformBy` carries every context,
its location and direction, its width and box stretched: scaled by 2 about the origin, a context of 1:2 at (60, 44), 80
wide in a box 40, goes to (120, 88), 160 by 80. An INSERT of contexts stands at its context's point, turned by its angle
and scaled by its factors, so its `BlockTransform` and what it places: the valve of the sample whose record says (13.883,
279.776) unturned, and whose context of 1:1 says (113.883, 279.776) turned 45 degrees and scaled by 2, stands there.
`Position` and `Rotation` set write its context, and its record where that is the default; `ScaleFactors` set writes every
context, each the factors times the scale shown over its own (3 at 1:1 is 6 in the context of 1:2); `TransformBy` carries
each context from its own point, angle and factors. An INSERT of an annotative block, or an attribute of one, that holds no
context is shown at 1:1 (`HasContext`), and an ATTRIB is annotative as its INSERT is, whatever its own AcadAnnotative says;
in a block that is not annotative, an ATTRIB is annotative where its own data says 1 and it holds a context, as AutoCAD
2021 read the attribute it made of an annotative definition in such a block, and not where it holds none.
An annotative attribute made of several lines writes its MTEXT into every context, its second point the MTEXT's location
and the MTEXT's own context embedded after the 290, and `TransformBy` carries that MTEXT; its `MTextAttribute` is that of
the context it is read at, as tall as the attribute. Any attribute made of several lines (`IsMTextAttribute`) left,
centred or right on its baseline is held by the top left, centre or right of its MTEXT one text height above its point,
or its second point where it is not left, whatever the font, its first point kept: the value B-12 2.5 high at (50, 59)
becomes the MTEXT held by its top left at (50, 61.5). Where a font measures the words, the centre and the right are
counted from the first point by the MTEXT's width, half and whole, as AutoCAD counts them; a definition, drawn as its tag,
may so stand off its second point. An aligned, fitted or middle one is held centred (by its top on the baseline and for
top, its middle, its bottom), half the MTEXT's width along its baseline from the first point.

### Copies of annotative objects

A copy (`Clone`, `GetTransformedCopy`) of an annotative text, attribute, MTEXT or INSERT carries the contexts of its
original, and those of an INSERT's ATTRIBs, as AutoCAD 2021's copy keeps them: in no file it is shown at its original's
scales and reads where its original is read; added to a drawing, it is given an extension dictionary of those contexts, as
AutoCAD writes its copy's. Added to another drawing, by `AppendEntity`, `WblockCloneObjects` or `Insert`, each context stands
on that drawing's scale of its scale's name, as AutoCAD 2021 puts it: one of the same units as it is, one the list has not
added to it, and one of the name of other units added as the name and `_1` (S7 of 1:3 copied into a drawing whose S7 is 1:7
stands on an S7_1 of 1:3); an annotative INSERT's block comes annotative. A drawing older than R2007, which holds no list of
scales, takes the copy given the placing it is read at. Moved by
`TransformBy`, a copy carries every context. `GetTransformedCopy` of an MTEXT or an INSERT moves every context too, but
that of a TEXT, ATTDEF or ATTRIB moves the context it is shown at alone, and its record's point and angle only where that
is the default, as AutoCAD 2021 moves it: moved by (10, 5), the TEXT shown at (11, 12) at 1:1 beside its default of 1:2 at
(40, 12) is shown at (21, 17), its context of 1:2 left at (40, 12). An annotative MTEXT's `SetAttachmentMovingLocation`
moves it by the width of the context it is read at and writes that context, its record where it is the default; an INSERT's
`BlockTransform` set writes the context it is read at, as its point, angle and scale factors are. Scaled, an MTEXT's box
(46) is stretched with it, in columns or not. The point of a text not aligned left and an MTEXT's extents, which AutoCAD
works out from the font, are not read as AutoCAD reads them.

### Normal

`Normal` set keeps what AutoCAD 2021 keeps, annotative or not: a TEXT, an ATTDEF, an ATTRIB, an INSERT, a SOLID, an LWPOLYLINE,
a POLYLINE and a HATCH keep their points, turn and contexts in their plane, the new normal written alone, so that a TEXT at
(11, 12, 0) turned 0.3 given (0, 0.6, 0.8) stands at (-11, -9.6, 7.2), still turned 0.3, and an INSERT at (300, 100, 0) at
(-300, -80, 60), its ATTRIBs carried with it; an MTEXT keeps its location and reads along the x axis of the new plane,
(-1, 0, 0); a LINE, a POINT, a CIRCLE and an ARC keep their points or centre in the world. A DIMENSION keeps its points in
the world, where AutoCAD lays its dimension line and text on the new plane. An attribute of letters 0.7 wide made of
several lines keeps its width factor, its MTEXT's words opening with `\W0.7000;`.

An MTEXT whose record gives neither a direction (11) nor an angle (50) reads along the world's x axis put into its plane,
as AutoCAD 2021 draws it, not along the plane's own x axis, and its `Direction` is (1, 0, 0) whatever the normal, as
AutoCAD gives it: on the normal (0, 0, -1) its `Rotation` is pi; on (0.6, 0, -0.8) it is turned a quarter, reading along
(0.8, 0, 0.6); on (1, 0, 0), whose plane holds no part of that axis, it reads along the plane's x axis. Take the direction
an MTEXT is drawn along from its `Rotation`. So an MTEXT along x mirrored across a level line is written with no direction, as AutoCAD writes it,
and one given a normal whose plane's x axis reads otherwise is written with that direction, 11 of (-1, 0, 0) for
(0, 0, -1). A direction is left out only where it is the world's own x axis (1, 0, 0), whether the record gave one or not,
as AutoCAD 2021 leaves it: an MTEXT with none, turned 25 degrees about y, reads along (0.906, 0, -0.423) as the world's
x axis put into the new plane reads, and is written with that direction all the same; one along x of the normal (0, 1, 0)
that is moved loses its 11 of (1, 0, 0).

### The codes of an MTEXT

`DxfMText` names the codes of an MTEXT as AutoCAD's `MText` does: `ParagraphBreak` and `LineBreak` are `\P`, `UnderlineOn` is
`\L`, `HeightChange` `\H`, `BlockBegin` `{`, and so the 19 of them. `ContentsRTF` gives its words as RTF, the style's font
first in the font table, and `SetContentsRtf` reads RTF into them: paragraphs, columns, groups, fonts with bold and italic,
colours of AutoCAD's index, the lines under and through, tabs, line feeds (as `\line`), spaces that do not break and
letters are carried over, %% and what follows it kept as written, `x%%dy` and `x%%%y` as they are, as AutoCAD 2021's
`ContentsRTF` keeps them; the
heights, widths, slants, tracking and alignments of the letters, the paragraph's settings and the line over them are left
out, and a stack is its two parts with a slash between. `B-12\P{\C1;\LM16\l}` in the style Standard of the font txt is
`{\rtf1\ansi\deff0{\fonttbl{\f0{\*\ghfontfile}txt;}}{\colortbl ;\red255\green0\blue0;}B-12\par {\cf1 \ul M16\ulnone }\par}`,
a font's file marked by the group `{\*\ghfontfile}` other readers pass over and the last paragraph closed by a mark, which
`SetContentsRtf` leaves out; that RTF comes back as `B-12\P\C1;\LM16`, the same words in the same look, `abc\P` as `abc\P`
and `\Fromans;abc` as `\Fromans;abc`.

### Symbols

**Symbols.** [`DxfTextSymbols`](xref:GeometryHelper.Dxf.DxfTextSymbols) holds the symbols of AutoCAD's text editor, so that the words of a TEXT, an MTEXT, an
attribute or a dimension, written by hand or by an AI, take one without its code: the 21 letters its Symbol menu enters
and its help lists, each the letter itself, `Degree` °, `PlusMinus` ±, `Diameter` ∅ (U+2205, not the Latin letter Ø),
`AlmostEqual`, [`Angle`](xref:GeometryHelper.Angle), `BoundaryLine`, `CenterLine`, `Delta`, `ElectricalPhase`, `FlowLine`, `Identity`,
`InitialLength`, `MonumentLine`, `NotEqual`, `Ohm`, `Omega`, `PropertyLine`, `Subscript2`, `Squared`, `Cubed` and
`NonBreakingSpace`, and the menu's control codes `DegreeCode` (`%%d`), `PlusMinusCode` (`%%p`) and `DiameterCode`
(`%%c`), which the words keep as written and AutoCAD draws as the signs:

```csharp
var label = new DxfMText { Contents = DxfTextSymbols.Diameter + "20", Location = new GeoPoint3(0, 0, 0), TextHeight = 2.5 };
```

A letter is written as AutoCAD writes it: as it is from R2007 on, and before as itself where the code page has it (°, ±,
², ³ and the space that does not break, in ANSI_1252) and as its escape where it has not, so that ∅20 in an MTEXT of R2004
is `\U+220520`. Each of the 21, written by the library into an MTEXT, a TEXT, an attribute and a dimension of R2004 and of
R2018, was read back by AutoCAD 2021 as the same letter in all 210 readings, and AutoCAD wrote its own texts of them in the
same bytes. The four of the private range, `BoundaryLine`, `FlowLine`, `InitialLength` and `MonumentLine`, show only in
AutoCAD's own fonts. `%%c` is read as ∅, `Diameter`, by `Text` and [`DxfReader`](xref:GeometryHelper.Dxf.DxfReader), as AutoCAD 2021 gives it in an MTEXT's
`Text`.

## See also

- [Blocks and attributes](blocks.md): attributes.
- [Hatches, leaders and dimensions](annotation.md): dimension texts.
- [Editing rules and what the model does not do](rules.md).

## Runs of an MTEXT

Where the look changes inside a line of an MTEXT of a TrueType font (a colour, `\T`, a line under it), the next run begins
where the last letter before it is inked to, where that is past the pen, as AutoCAD 2021 places it: in Arial 9 high the
`i` of `{\C1;A}i` stands at 8.4045, not at the A's advance of 8.3861, and after an italic `f` the difference is 1.63.
Tracked close (`\T0.75`), the letter that begins a run is measured by both its sides, so that `" i"` is 2.9407 wide.
