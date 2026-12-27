using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    // The fonts the drawing's words are measured in, as AutoCAD finds them on its support path.
    public sealed partial class DxfDatabase
    {
        private string _fontSearchPath = string.Empty;
        private DxfFonts _fonts;
        private Dictionary<string, DxfFonts> _borrowed;

        /// <summary>
        /// Gets or sets the folders the SHX and TrueType fonts of the drawing's text styles are looked for in, separated by
        /// semicolons and searched in their order, as AutoCAD looks for them on its support path; empty, as a drawing is opened
        /// or made, for none.
        /// </summary>
        /// <value>
        /// <para>
        /// Empty, no font is read and every entity is laid out as the library lays it out without fonts: nothing is read from
        /// the disk and nothing is logged. Given folders, a style's font file (<c>romans.shx</c>, <c>txt</c> read as
        /// <c>txt.shx</c>, <c>arial.ttf</c>) is read from the first that holds it, once, and the words of the drawing are measured in it where
        /// AutoCAD 2021 needs their width to place what it places by them, as it measures them: a TEXT, ATTRIB or ATTDEF
        /// justified other than left on its baseline stands where its words put it about its second point, and an aligned or
        /// fitted one takes the height or width its two points give; its <see cref="DxfEntity.GeometricExtents"/> are its
        /// words' ink; an MTEXT is laid out in lines, its paragraphs wrapped at its width, and gives the
        /// <see cref="DxfMText.ActualWidth"/>, <see cref="DxfMText.ActualHeight"/>, <see cref="DxfEntity.GeometricExtents"/> and
        /// exploded TEXTs of them (check F4); a multileader lands a leader on the right of its words of one line; an
        /// attribute definition is taken into a flip. "ABC" of txt.shx, 4 high and centred on (100, 50, 0), stands at
        /// (94.667, 50, 0), the ink of its letters 10.667 wide, and of arial.ttf at (94.259, 50, 0); with no fonts it stays
        /// where it stood.
        /// </para>
        /// <para>
        /// A TrueType font (.ttf, .ttc or .otf) is measured as AutoCAD 2021 measures it (checks F1a and F2): a text's height the
        /// top of the font's A, no pair of letters kerned, a TEXT boxed from the start of its baseline to its last pen, its
        /// bottom on the font's usWinDescent, and %%c the font's diameter sign, else its Ø. A style that names a typeface
        /// (<see cref="DxfTextStyleTableRecord.Font"/>) is measured where its file is that typeface, bold and italic as the
        /// style says, as AutoCAD draws the style by its typeface; a collection (.ttc) by its first face, where the style
        /// names it.
        /// </para>
        /// <para>
        /// A style's big font (<see cref="DxfTextStyleTableRecord.BigFontFileName"/>) is read from the same folders and its
        /// letters drawn beside the style's SHX font as AutoCAD 2021 draws them (check F3): a text's letters read in the code
        /// page AutoCAD gives the big font's name, GBK for gbcbig.shx, Big5 for chineset.shx, Shift-JIS for bigfont.shx,
        /// extfont.shx, extfont2.shx and @extfont2.shx, and Korean for whgtxt.shx, whgdtxt.shx, whtgtxt.shx and whtmtxt.shx,
        /// so that 中 is gbcbig.shx's D6D0 and chineset.shx's A4A4; a letter of two bytes the big font has drawn from it, but
        /// °, ± and ∅; a byte alone the font's letter, else the big font's; a space the big font's where it has one; and a
        /// letter neither font has the big font's question mark where it has one. "A中B" of txt.shx and gbcbig.shx, 4 high and
        /// centred on (100, 50, 0), stands at (95.211, 50, 0), as AutoCAD puts it. A big font of another name, or named with
        /// its folder, AutoCAD reads in no code page, and its texts are measured where every letter is of ASCII. On .NET, not
        /// .NET Framework, the code pages of big fonts are read where <c>CodePagesEncodingProvider</c> is registered, as for a
        /// DXF of them. A TrueType style's big font is not drawn.
        /// </para>
        /// <para>
        /// A style that names a typeface and no file, or a file that is in none of the folders, is measured in the face of
        /// that typeface, and one of a missing file and no typeface in the family the file is named after. A TEXT takes the
        /// symbols and the Chinese and Japanese letters its TrueType font lacks from the fonts Windows links to the font's
        /// family, read from Windows' own Fonts folder by the registry's <c>SystemLink</c> list, where AutoCAD draws them as
        /// the linked font has them: the diameter sign of tahoma.ttf is MS UI Gothic's. A family whose list opens with a
        /// scaled entry is not followed, and nothing is linked outside Windows.
        /// </para>
        /// <para>
        /// The results follow the fonts supplied, so that they differ between machines and between versions of a font, as
        /// AutoCAD's drawings do. Fonts of shapes are not measured, nor one beside a big font, a multibyte code (<c>\M+</c>)
        /// beside a big font, TrueType fonts of CFF outlines or of symbols, a style of another typeface than its file, a
        /// collection a style names by no typeface, and a TEXT of a letter neither its font nor a linked one gives: a style of
        /// one of these, or of a font in none of the folders that no face stands for, lays its words out as with no fonts, the
        /// log saying so at Debug once a file, and a file that is found but is no font, or cannot be read, is said at Warn;
        /// nothing throws. Each set reads the fonts anew; <see cref="BorrowFonts(string)"/> shares one set. No folder that is
        /// not given is looked in for a style's font, not the Fonts folder of Windows, and AutoCAD's FONTALT, which a drawing
        /// does not say, puts in no font.
        /// </para>
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the path set is null.</exception>
        public string FontSearchPath
        {
            get => _fontSearchPath;
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                _fontSearchPath = value;
                _fonts = value.Trim().Length == 0 ? null : new DxfFonts(value);
            }
        }

        /// <summary>
        /// Sets <see cref="FontSearchPath"/> to a path for as long as the returned scope lives, measuring in one set of fonts that
        /// every borrow of that path in this drawing shares, and puts back the path and the fonts the drawing had when the scope is
        /// disposed.
        /// </summary>
        /// <param name="path">The folders of the fonts, as <see cref="FontSearchPath"/>; empty for none.</param>
        /// <returns>The scope; dispose it to put back what the drawing measured in before.</returns>
        /// <remarks>
        /// <para>
        /// Setting <see cref="FontSearchPath"/> reads the fonts anew each time, so that a code page registered since is picked
        /// up; code that sets it and puts it back round each text it measures (a text's <see cref="DxfEntity.GeometricExtents"/>
        /// in a loop of 2 000) looks for the font file and reads it again 2 000 times, some 0.12 ms each for an SHX font. A
        /// borrow reads each font of a path once for the life of the drawing, however many times and in however many scopes it is
        /// borrowed, and what it measures is what the same path set measures: "ABC" of txt.shx, 4 high and centred on
        /// (100, 50, 0), stands at (94.667, 50, 0) either way.
        /// </para>
        /// <para>
        /// The set of a path is kept by the drawing, the path spelled as it is given, so that "D:\Fonts" and "d:\fonts" are two
        /// sets. A font file that changes on disk, or a code page registered after the set was first used, is not seen by a
        /// borrow of that path again: set <see cref="FontSearchPath"/> itself to read the fonts anew. A path set inside a scope
        /// is put back like any other when the scope is disposed. Scopes nest, and each puts back what was there when it began.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        public IDisposable BorrowFonts(string path) => BorrowFonts(path, false);

        /// <summary>
        /// <see cref="BorrowFonts(string)"/> for a program that draws a missing font of no extension in a replacement of its
        /// own: with <paramref name="bareNamesAreShx"/> the name of one of AutoCAD's own SHX fonts ("txt", "romans") with no
        /// extension is that font's alone, as one ending .shx, and is not measured in the family of that name, where AutoCAD
        /// has put its txt.ttf into the Fonts folder of Windows. Any other name of no extension ("Tahoma", "arial") is
        /// measured in the family AutoCAD 2021 draws it in. A typeface a style names is looked for as ever. A TrueType file of
        /// a style that Windows has not installed is taken as missing, though a folder has it, as AutoCAD 2021 draws it in its
        /// replacement: arial.ttf under another name beside the drawing is not measured, where <see cref="BorrowFonts(string)"/>
        /// measures it in the file supplied.
        /// </summary>
        internal IDisposable BorrowFonts(string path, bool bareNamesAreShx)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            var scope = new FontScope(this, _fontSearchPath, _fonts);
            DxfFonts fonts = null;

            if (path.Trim().Length > 0)
            {
                if (_borrowed == null)
                {
                    _borrowed = new Dictionary<string, DxfFonts>(StringComparer.Ordinal);
                }

                // No path holds a '|', so that the two sets of a path are kept apart.
                string key = bareNamesAreShx ? "|" + path : path;

                if (!_borrowed.TryGetValue(key, out fonts))
                {
                    fonts = new DxfFonts(path, bareNamesAreShx);
                    _borrowed.Add(key, fonts);
                }
            }

            _fontSearchPath = path;
            _fonts = fonts;
            return scope;
        }

        /// <summary>The path and fonts a drawing had before a <see cref="BorrowFonts(string)"/>, put back once when it is disposed.</summary>
        private sealed class FontScope : IDisposable
        {
            private readonly DxfDatabase _database;
            private readonly string _path;
            private readonly DxfFonts _fonts;
            private bool _disposed;

            internal FontScope(DxfDatabase database, string path, DxfFonts fonts)
            {
                _database = database;
                _path = path;
                _fonts = fonts;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _database._fontSearchPath = _path;
                _database._fonts = _fonts;
            }
        }

        /// <summary>The fonts of <see cref="FontSearchPath"/>, read as they are first asked for; null where it gives no folder.</summary>
        internal DxfFonts Fonts => _fonts;
    }
}
