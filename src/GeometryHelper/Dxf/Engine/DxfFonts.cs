using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The SHX and TrueType fonts of a drawing, found in the folders of its <see cref="DxfDatabase.FontSearchPath"/> in their
    /// order and read once each, by the full path of the file and the place of the face in a .ttc; and the lines of words measured in them as AutoCAD 2021
    /// measures them (checks F1a and F2): "ABC" of txt.shx 4 high is inked from 0 to 10.667, the advances of A and B, 6 each,
    /// and the ink of C, 4, times 4/6; of arial.ttf from -0.008 to 11.269, its units 4/1466 of the drawing's, 1466 the top of
    /// its A.
    /// </summary>
    /// <remarks>
    /// A style is measured where its font is an SHX font of letters (<c>txt</c> read as <c>txt.shx</c>), or a TrueType font
    /// of a .ttf, .ttc or .otf file of glyf outlines that is the face AutoCAD draws the style in, found in those folders; not
    /// where it is a font of shapes, one written down the page, a TrueType font of CFF outlines or of symbols, one named by
    /// its typeface alone, or one not found, each of which the drawing's entities lay out as they did with no fonts, the log
    /// saying so once a file at Debug; a file found but not read as a font is said once at Warn. A style of an SHX font and a
    /// big font (<see cref="DxfTextStyleTableRecord.BigFontFileName"/>) found in those folders is measured as AutoCAD 2021
    /// draws it (check F3), each letter from one font or the other as <see cref="Text"/> says; one whose big font is not
    /// found or read only where every letter is its main font's; and a TrueType style's big font is not drawn at all.
    /// </remarks>
    internal sealed class DxfFonts
    {
        // The code page of each big font AutoCAD 2021 knows by its name (check F3), the letters of a text read in it to the
        // big font's numbers: 中 is D6D0 in gbcbig.shx (GBK), A4A4 in chineset.shx (Big5) and 9286 in extfont.shx (Shift-JIS).
        // AutoCAD reads a big font of another name, or one named with its folder, in none of them.
        private static readonly Dictionary<string, int> BigPages = new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase
        )
        {
            { "bigfont", 932 },
            { "extfont", 932 },
            { "extfont2", 932 },
            { "@extfont2", 932 },
            { "gbcbig", 936 },
            { "whgdtxt", 949 },
            { "whgtxt", 949 },
            { "whtgtxt", 949 },
            { "whtmtxt", 949 },
            { "chineset", 950 },
        };

        // The byte of each ASCII letter, which is its own in every code page, read but never written.
        private static readonly byte[][] Ascii = Enumerable.Range(0, 0x80).Select(c => new[] { (byte)c }).ToArray();

        // The code pages of the big fonts, got once a set of the path, so that a page registered after one set is got at the next.
        private readonly Dictionary<int, Encoding> _pages = new Dictionary<int, Encoding>();
        private readonly string[] _folders;
        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly Dictionary<string, DxfFont> _fonts = new Dictionary<string, DxfFont>(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly Dictionary<string, List<(string[] Families, int Style)>> _names = new Dictionary<
            string,
            List<(string[], int)>
        >(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _said = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        // The SHX fonts AutoCAD 2021 installs, which a name of no extension names before any family does where the caller draws
        // a missing one itself: the TrueType files of the same names that AutoCAD puts into the Fonts folder of Windows,
        // txt____.ttf and romans__.ttf, are other fonts.
        private static readonly HashSet<string> AutoCadShxNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "txt",
            "monotxt",
            "simplex",
            "complex",
            "italic",
            "italicc",
            "italict",
            "romans",
            "romanc",
            "romand",
            "romant",
            "scripts",
            "scriptc",
            "greeks",
            "greekc",
            "gothice",
            "gothicg",
            "gothici",
            "symap",
            "symath",
            "symeteo",
            "symusic",
            "syastro",
            "iso",
            "isocp",
            "isocp2",
            "isocp3",
            "isoct",
            "isoct2",
            "isoct3",
            "amgdt",
            "gdt",
            "whgtxt",
            "whgdtxt",
            "whtgtxt",
            "whtmtxt",
            "ltypeshp",
            "bigfont",
            "extfont",
            "extfont2",
        };

        // Whether AutoCAD's own SHX names, written with no extension, are SHX fonts' alone, so that no family is looked for by them.
        private readonly bool _bareNamesAreShx;

        /// <summary>The fonts of the folders of a search path, separated by semicolons, those of no name passed over.</summary>
        internal DxfFonts(string searchPath, bool bareNamesAreShx = false)
        {
            _bareNamesAreShx = bareNamesAreShx;
            var folders = new List<string>();

            foreach (string folder in searchPath.Split(';'))
            {
                if (folder.Trim().Length > 0)
                {
                    folders.Add(folder.Trim());
                }
            }

            _folders = folders.ToArray();
        }

        /// <summary>
        /// The font of a style, and the big font beside it, null where the style names none or its font is a TrueType font,
        /// whose big font AutoCAD 2021 does not draw (check F3); null where it is not measured: a font of shapes, one written
        /// down the page unless <paramref name="allowVertical"/> is true and the font is SHX (a TrueType style forced vertical
        /// is left unmeasured; AutoCAD draws its letters horizontally and justifies by the vertical rule), one not found or not
        /// read, a big font, and a TrueType font that is not the face AutoCAD 2021 draws the style in (check F2): one of
        /// another typeface, bold or italic than the style's <see cref="DxfFontDescriptor"/> (arial.ttf for Arial bold, which
        /// AutoCAD draws in arialbd.ttf), or a collection of a style of no typeface, which AutoCAD does not load. Of a
        /// collection, the face the style's typeface names, whichever its place: MS PGothic of msgothic.ttc.
        /// </summary>
        internal DxfFont FontOf(DxfTextStyleTableRecord style, out Big big, bool allowVertical = false)
        {
            big = null;

            if (style == null || style.IsShapeFile || (style.IsVertical && !allowVertical))
            {
                return null;
            }

            string bigName = style.BigFontFileName.Trim();
            // A style of no file but a typeface AutoCAD 2021 draws in that face, as one whose file is missing.
            bool unnamed = style.FileName.Trim().Length == 0 && style.Font.TypeFace.Length > 0;
            DxfFont font = unnamed ? null : Find(style.FileName);

            // AutoCAD 2021 draws a TrueType file that Windows has not installed in its replacement, though it lies beside the
            // drawing: a program that draws a missing font itself has it so too.
            bool uninstalled = _bareNamesAreShx && font is DxfTrueTypeFont && !IsInstalled(style.FileName);
            font = uninstalled ? null : font;

            if (font == null && (unnamed || uninstalled || IsMissing(style.FileName)))
            {
                return style.IsVertical ? null : InPlaceOf(style.FileName, style.Font);
            }

            if (font is DxfShxFont shx && shx.IsBig)
            {
                lock (_lock)
                {
                    Say(
                        style.FileName.Trim() + "|main",
                        "DxfDatabase: the font "
                            + style.FileName.Trim()
                            + " is a big font, which a style draws beside its font and not as it; its texts are laid out as they are without fonts.",
                        true
                    );
                }

                return null;
            }

            if (!(font is DxfTrueTypeFont trueType))
            {
                big = font != null && bigName.Length > 0 ? BigOf(bigName) : null;
                return font;
            }

            if (style.IsVertical)
            {
                return null;
            }

            DxfFontDescriptor face = style.Font;

            // A collection's face is the one the style's typeface names, not its first: MS PGothic of msgothic.ttc.
            if (
                trueType.IsCollection
                && face.TypeFace.Length > 0
                && !trueType.IsFace(face.TypeFace, face.Bold, face.Italic)
                && FaceOfFile(style.FileName, face) is DxfTrueTypeFont namedFace
            )
            {
                trueType = namedFace;
            }

            if (
                !trueType.IsSymbols
                && (
                    face.TypeFace.Length == 0
                        ? !trueType.IsCollection
                        : trueType.IsFace(face.TypeFace, face.Bold, face.Italic)
                )
            )
            {
                return trueType;
            }

            string file = style.FileName.Trim();
            string named =
                face.TypeFace + (face.Bold ? " bold" : string.Empty) + (face.Italic ? " italic" : string.Empty);

            lock (_lock)
            {
                Say(
                    file + "|" + named,
                    trueType.IsSymbols
                            ? "DxfDatabase: the font "
                                + file
                                + " is a font of symbols, some of whose letters AutoCAD 2021 draws from other fonts; its texts are laid out as they are without fonts."
                        : face.TypeFace.Length == 0
                            ? "DxfDatabase: a style names the collection "
                                + file
                                + " but no typeface, which AutoCAD does not load; its texts are laid out as they are without fonts."
                        : "DxfDatabase: a style names the typeface "
                            + named
                            + ", which the font "
                            + file
                            + " ("
                            + trueType.TypeFace
                            + ") is not, and which AutoCAD draws it in; its texts are laid out as they are without fonts.",
                    false
                );
            }

            return null;
        }

        /// <summary>
        /// The big font of a style's file name, found as its font is, and the code page AutoCAD 2021 reads a text's letters in
        /// for it: of a name it knows, bare, its extension or not and of any case (<c>gbcbig</c>, <c>GBCBIG.SHX</c>), and none
        /// for another, or one written with its folder; its font null where it is not found or is no big font, said once at
        /// Debug, as is a code page the runtime has not got (on .NET without <c>CodePagesEncodingProvider</c> registered).
        /// </summary>
        private Big BigOf(string name)
        {
            DxfFont found = Find(name);

            if (!(found is DxfShxFont shx) || !shx.IsBig)
            {
                if (found != null)
                {
                    lock (_lock)
                    {
                        Say(
                            name + "|big",
                            "DxfDatabase: the big font "
                                + name
                                + " is no big font; its texts are laid out as they are without fonts where a letter is not their font's.",
                            false
                        );
                    }
                }

                return new Big(null, null);
            }

            Encoding page = null;
            string bare = name.EndsWith(".shx", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4)
                : name;

            if (name.IndexOfAny(new[] { '\\', '/', ':' }) < 0 && BigPages.TryGetValue(bare, out int number))
            {
                lock (_lock)
                {
                    if (!_pages.TryGetValue(number, out page))
                    {
                        try
                        {
                            // No best fit: a letter the page has not is none (check F3, the yen sign of chineset.shx drawn from txt.shx).
                            page = Encoding.GetEncoding(
                                number,
                                new EncoderReplacementFallback(string.Empty),
                                DecoderFallback.ReplacementFallback
                            );
                        }
                        catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                        {
                            page = null;
                        }

                        _pages.Add(number, page);
                    }
                }

                if (page == null)
                {
                    lock (_lock)
                    {
                        Say(
                            name + "|page",
                            "DxfDatabase: the code page "
                                + number.ToString(CultureInfo.InvariantCulture)
                                + " of the big font "
                                + name
                                + " is not in the runtime (register CodePagesEncodingProvider); its texts are measured where every letter is of ASCII.",
                            false
                        );
                    }
                }
            }

            return new Big(shx, page);
        }

        /// <summary>A style's big font and the code page AutoCAD 2021 reads its letters in: the font null where it is not found or read, the page null where AutoCAD reads it in none (a font of another name) or the runtime has it not.</summary>
        internal sealed class Big
        {
            internal Big(DxfShxFont font, Encoding page)
            {
                Font = font;
                Page = page;
            }

            /// <summary>The big font; null where it is not found or read.</summary>
            internal DxfShxFont Font { get; }

            /// <summary>The code page its letters are read in; null for none.</summary>
            internal Encoding Page { get; }
        }

        /// <summary>The font of a file's name, <c>.shx</c> added where it has no extension, from the first folder that has it; null where none has it, it is no SHX or TrueType file, or it is no font.</summary>
        internal DxfFont Find(string fileName)
        {
            string name = (fileName ?? string.Empty).Trim();

            lock (_lock)
            {
                if (!_paths.TryGetValue(name, out string path))
                {
                    path = Locate(name);
                    _paths.Add(name, path);
                }

                if (path == null)
                {
                    return null;
                }

                return FaceAt(path, 0);
            }
        }

        /// <summary>
        /// The font a text style of a TrueType file is given (see <see cref="DxfTrueTypeFont.Describe"/>), the file read from
        /// the first folder that has it, with nothing kept and nothing said: the fonts are asked of it again, and speak then,
        /// where its words are measured. Empty where no folder has the file or it is no font read.
        /// </summary>
        internal DxfFontDescriptor DescriptorOf(string fileName)
        {
            try
            {
                string file = Path.GetFileName(fileName);

                foreach (string folder in _folders)
                {
                    string path = Path.GetFullPath(Path.Combine(folder, file));

                    if (Has(folder, path))
                    {
                        byte[] bytes = File.ReadAllBytes(path);
                        return DxfTrueTypeFont.IsCff(bytes, 0)
                            ? default
                            : DxfTrueTypeFont.Read(bytes, 0)?.Describe() ?? default;
                    }
                }
            }
            catch (Exception e)
                when (e is ArgumentException
                    || e is NotSupportedException
                    || e is IOException
                    || e is UnauthorizedAccessException
                    || e is System.Security.SecurityException
                ) { }

            return default;
        }

        // The families, and the bold and italic, of each face of each TrueType file of the folders, read from its head and name
        // tables when a typeface is first asked for: by folder, then by name, then by the face's place in its file.
        private List<(string Path, int Face, string[] Families, int Style)> _faces;

        /// <summary>
        /// The TrueType font of a typeface, bold or not and italic or not, as <c>\f</c> names it in an MTEXT: the first face of
        /// the files of the folders, by folder, then by name, then by its place in a collection, that is that face, as
        /// <see cref="DxfTrueTypeFont.IsFace"/> tells; null where none is, or the file cannot be read.
        /// </summary>
        internal DxfFont Face(string typeFace, bool bold, bool italic)
        {
            lock (_lock)
            {
                if (_faces == null)
                {
                    _faces = new List<(string, int, string[], int)>();

                    foreach (string folder in _folders)
                    {
                        foreach (string path in Listing(folder))
                        {
                            if (!IsTrueType(path))
                            {
                                continue;
                            }

                            List<(string[] Families, int Style)> names = NamesOf(path);

                            for (int i = 0; i < names.Count; i++)
                            {
                                if (names[i].Families != null)
                                {
                                    _faces.Add((path, i, names[i].Families, names[i].Style));
                                }
                            }
                        }
                    }
                }

                foreach ((string path, int face, string[] families, int style) in _faces)
                {
                    if (IsNamed(families, style, typeFace, bold, italic))
                    {
                        return FaceAt(path, face);
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// Whether a font's file is one Windows has installed, by its name alone, whatever folder it is written with: in its
        /// Fonts folder or the user's own. True where there is no such folder, outside Windows.
        /// </summary>
        private static bool IsInstalled(string fileName)
        {
            string machine = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string user = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string file = Path.GetFileName(fileName.Trim());

            return machine.Length == 0
                || Has(machine, Path.Combine(machine, file))
                || (
                    user.Length > 0
                    && Has(
                        Path.Combine(user, "Microsoft", "Windows", "Fonts"),
                        Path.Combine(user, "Microsoft", "Windows", "Fonts", file)
                    )
                );
        }

        /// <summary>Whether no folder has the file a style names: not whether the file is read, and not for a style that names none.</summary>
        private bool IsMissing(string fileName)
        {
            string name = (fileName ?? string.Empty).Trim();

            lock (_lock)
            {
                // Found already, or not, by the Find of the style's font.
                return name.Length > 0 && _paths[name] == null;
            }
        }

        /// <summary>
        /// The TrueType face AutoCAD 2021 draws a style in that names no file, or one it does not find: that of the style's typeface, bold and
        /// italic as it says, whatever the file's name (nosuch.shx of the typeface Times New Roman is drawn in times.ttf); else,
        /// for a style of no typeface, the family the file is named after ("Times New Roman.ttf", "Arial Black.ttf" for
        /// ariblk.ttf, "Courier New" of no extension). Null where the folders have no such face, or one of symbols: AutoCAD then
        /// takes its FONTALT, which a drawing does not say, so that such texts are not measured. The folders' names are read
        /// when a style first asks.
        /// </summary>
        private DxfFont InPlaceOf(string fileName, DxfFontDescriptor face)
        {
            string typeFace = face.TypeFace;
            bool bold = face.Bold;
            bool italic = face.Italic;

            if (typeFace.Length == 0)
            {
                string name = (fileName ?? string.Empty).Trim();
                int dot = name.LastIndexOf('.');
                string extension = dot < 0 ? string.Empty : name.Substring(dot);

                // A missing SHX font is not looked for by its name, nor one of AutoCAD's own SHX names of no extension where the
                // caller draws such itself.
                if (
                    extension.Equals(".shx", StringComparison.OrdinalIgnoreCase)
                    || (_bareNamesAreShx && AutoCadShxNames.Contains(name))
                )
                {
                    return null;
                }

                typeFace = IsTrueType(name) ? name.Substring(0, dot) : name;
                bold = italic = false;
            }

            return Face(typeFace, bold, italic) is DxfTrueTypeFont found && !found.IsSymbols ? found : null;
        }

        /// <summary>The face of a style's file that its typeface names; null where it has none.</summary>
        private DxfFont FaceOfFile(string fileName, DxfFontDescriptor face)
        {
            lock (_lock)
            {
                // Found already, by the Find of the style's font.
                string path = _paths[(fileName ?? string.Empty).Trim()];
                List<(string[] Families, int Style)> names = NamesOf(path);

                for (int i = 0; i < names.Count; i++)
                {
                    if (IsNamed(names[i].Families, names[i].Style, face.TypeFace, face.Bold, face.Italic))
                    {
                        return FaceAt(path, i);
                    }
                }

                return null;
            }
        }

        /// <summary>The names of the faces of a file, read once: a style of a face after the first asks for them for each of its texts. Held under <c>_lock</c>.</summary>
        private List<(string[] Families, int Style)> NamesOf(string path)
        {
            if (!_names.TryGetValue(path, out List<(string[] Families, int Style)> names))
            {
                names = DxfTrueTypeFont.ReadNames(path);
                _names.Add(path, names);
            }

            return names;
        }

        /// <summary>Whether a face of these families and <c>macStyle</c> is the one a typeface, bold or not and italic or not, names.</summary>
        private static bool IsNamed(string[] families, int style, string typeFace, bool bold, bool italic) =>
            families != null
            && (style & 3) == ((bold ? 1 : 0) | (italic ? 2 : 0))
            && families.Contains(typeFace, StringComparer.OrdinalIgnoreCase);

        /// <summary>The font of a face of a file, read once; null where it cannot be read.</summary>
        private DxfFont FaceAt(string path, int face)
        {
            // No path holds a '|', so a face past the first has a key of its own.
            string key = face == 0 ? path : path + "|" + face.ToString(CultureInfo.InvariantCulture);

            if (!_fonts.TryGetValue(key, out DxfFont font))
            {
                font = Load(path, face);
                _fonts.Add(key, font);
            }

            return font;
        }

        private static readonly Func<string, IEnumerable<string>> Folder = FilesOf;

        /// <summary>
        /// What lists a folder's files, the full path of each: replaced by the tests of a program that draws with the library,
        /// which hide some of them so as to see the drawing as a machine without them shows it.
        /// </summary>
        internal static Func<string, IEnumerable<string>> Listing = Folder;

        // Whether a folder holds a file: it is there, and, where the listing is replaced, listed.
        private static bool Has(string folder, string path) =>
            File.Exists(path)
            && (ReferenceEquals(Listing, Folder) || Listing(folder).Contains(path, StringComparer.OrdinalIgnoreCase));

        /// <summary>The files of a folder, by name; none where it cannot be listed.</summary>
        private static IEnumerable<string> FilesOf(string folder)
        {
            try
            {
                string full = Path.GetFullPath(folder);
                return Directory.Exists(full)
                    ? Directory.GetFiles(full).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
                    : new string[0];
            }
            catch (Exception e)
                when (e is ArgumentException
                    || e is NotSupportedException
                    || e is IOException
                    || e is UnauthorizedAccessException
                    || e is System.Security.SecurityException
                )
            {
                return new string[0];
            }
        }

        /// <summary>The full path of a font's file in the first folder that has it; null, said once at Debug, where it is no SHX or TrueType file (.shx, .ttf, .ttc, .otf) or none has it.</summary>
        private string Locate(string name)
        {
            string file;

            try
            {
                file = Path.GetFileName(name);

                if (file.Length > 0 && Path.GetExtension(file).Length == 0)
                {
                    file += ".shx";
                }
            }
            catch (ArgumentException)
            {
                file = string.Empty;
            }

            if (file.Length == 0 || !(IsShx(file) || IsTrueType(file)))
            {
                Say(
                    name,
                    "DxfDatabase: the font "
                        + (name.Length == 0 ? "of no name" : name)
                        + " is not of an SHX or TrueType file (.shx, .ttf, .ttc, .otf), which are all the library measures; its texts are laid out as they are without fonts.",
                    false
                );
                return null;
            }

            foreach (string folder in _folders)
            {
                try
                {
                    string path = Path.GetFullPath(Path.Combine(folder, file));

                    if (Has(folder, path))
                    {
                        return path;
                    }
                }
                catch (Exception e)
                    when (e is ArgumentException
                        || e is NotSupportedException
                        || e is IOException
                        || e is UnauthorizedAccessException
                        || e is System.Security.SecurityException
                    )
                {
                    continue;
                }
            }

            Say(
                name,
                "DxfDatabase: the font "
                    + file
                    + " is in none of the folders of FontSearchPath; its texts are laid out as they are without fonts.",
                false
            );
            return null;
        }

        /// <summary>
        /// The font of a face of a file, read: an SHX font of a .shx file, a TrueType font of any other; null, said once at Warn, where it
        /// cannot be read or is no SHX font of letters or TrueType font, and said once at Debug where it is a TrueType font of
        /// CFF outlines.
        /// </summary>
        private DxfFont Load(string path, int face)
        {
            DxfFont font = null;
            bool shx = IsShx(path);
            string why = shx
                ? "is no SHX font of shapes 1.0 or 1.1, unifont or big font, or is cut short"
                : "is no TrueType font of glyf outlines and a letter A, or is cut short";

            try
            {
                // A collection's bytes are held once, by its first face, however many of its faces are drawn.
                byte[] bytes =
                    face > 0 && _fonts.TryGetValue(path, out DxfFont first) && first is DxfTrueTypeFont read
                        ? read.Bytes
                        : File.ReadAllBytes(path);

                if (!shx && DxfTrueTypeFont.IsCff(bytes, face))
                {
                    Say(
                        path,
                        "DxfDatabase: the font "
                            + path
                            + " is of CFF outlines, whose ink the library does not read; its texts are laid out as they are without fonts.",
                        false
                    );
                    return null;
                }

                font = shx ? (DxfFont)DxfShxFont.Read(bytes) : DxfTrueTypeFont.Read(bytes, face);
            }
            catch (Exception e)
                when (e is IOException
                    || e is UnauthorizedAccessException
                    || e is System.Security.SecurityException
                    || e is NotSupportedException
                    || e is OutOfMemoryException
                )
            {
                why = "could not be read (" + e.Message + ")";
            }

            if (font == null)
            {
                Say(
                    path,
                    "DxfDatabase: the font " + path + " " + why + "; its texts are laid out as they are without fonts.",
                    true
                );
            }

            return font;
        }

        private static bool IsShx(string file) =>
            string.Equals(Path.GetExtension(file), ".shx", StringComparison.OrdinalIgnoreCase);

        private static bool IsTrueType(string file)
        {
            string extension = Path.GetExtension(file);
            return string.Equals(extension, ".ttf", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".ttc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".otf", StringComparison.OrdinalIgnoreCase);
        }

        private void Say(string key, string message, bool warn)
        {
            if (!_said.Add(key))
            {
                return;
            }

            if (warn)
            {
                GeometryHelperLog.Warn(message);
            }
            else
            {
                GeometryHelperLog.Debug(message);
            }
        }

        #region Measuring

        /// <summary>
        /// The letters of the words of a TEXT, ATTRIB or ATTDEF measured in a font, as AutoCAD 2021 lays them out:
        /// %%c, %%d and %%p the diameter, degree and plus-minus signs (U+2205, U+00B0 and U+00B1 of a unifont, 129,
        /// 127 and 128 of a font of shapes, and of a TrueType font U+00B0, U+00B1 and its U+2205, else its U+00D8),
        /// %%% a per cent sign, %%nnn (one to three digits) the letter of that number (code 0 skipped in an SHX font,
        /// kept for TrueType), a trailing %% or an unknown %% prefix stripped (and the letter after it too beside a
        /// big font), and a letter the font has not drawn as its question mark. Beside a big font that is read, each
        /// letter from the font or the big font as <see cref="Pick"/> says, a letter neither has drawn as the big
        /// font's question mark where it has one and else the font's, and the first letter of the font after letters
        /// of the big font that puts its pen down where it starts inked too where they began, as AutoCAD 2021 boxes
        /// it (check F3): txt and gbcbig "中A" 4 high from 0, not from 中's ink at 0.529, and " 中A" from 4. Null where
        /// a big font beside it that is not read would draw a letter, a TrueType font has not one, and for words of
        /// %%u, %%o or %%k, whose lines AutoCAD 2021 boxes them by (txt "%%u%%oA" 4 high centred on -1.4, not on the
        /// -1.333 of its letter), which are not measured; but those of %%u and %%o of a TrueType font, which AutoCAD
        /// does not box them by (check F1a, Arial "%%u%%oA" centred as "A").
        /// </summary>
        internal static DxfTextLine Text(
            DxfFont font,
            Big big,
            string words,
            double height,
            double widthFactor,
            bool vertical = false,
            double slant = 0.0
        )
        {
            var line = new DxfTextLine(font, vertical, slant);
            bool drawn = big?.Font != null;
            List<int> numbers = drawn ? new List<int>() : null;
            int i = 0;

            while (i < words.Length)
            {
                int number;

                if (words[i] == '%' && i + 1 < words.Length && words[i + 1] == '%')
                {
                    if (i + 2 >= words.Length)
                    {
                        i += 2;
                        continue;
                    }

                    char code = char.ToLowerInvariant(words[i + 2]);

                    if ((code == 'u' || code == 'o') && font is DxfTrueTypeFont)
                    {
                        i += 3;
                        continue;
                    }

                    if (code == 'u' || code == 'o' || code == 'k')
                    {
                        return null;
                    }

                    if (code == 'c' || code == 'd' || code == 'p' || code == '%')
                    {
                        number = code == '%' ? '%' : Sign(font, code, text: true);
                        i += 3;
                    }
                    else if (DxfReader.TryReadControlCodeNumber(words, i, out number, out int consumed))
                    {
                        i += consumed;

                        if (number == 0 && !(font is DxfTrueTypeFont))
                        {
                            continue;
                        }
                    }
                    else
                    {
                        i += 2;

                        if (drawn && i < words.Length)
                        {
                            CodePoint(words, ref i);
                        }

                        continue;
                    }
                }
                else
                {
                    number = drawn ? CodePoint(words, ref i) : NumberOf(font, words, ref i);
                }

                if (drawn)
                {
                    numbers.Add(number);
                }
                else if (!line.Add(number, widthFactor, height, big != null))
                {
                    return null;
                }
            }

            return !drawn || Drawn(line, font, big, numbers, null, widthFactor, height, true, vertical) ? line : null;
        }

        /// <summary>
        /// Adds letters to a line, each drawn from a font or the big font beside it as <see cref="Pick"/> says, at a width
        /// factor and height, or as each letter of an MTEXT is drawn where they are given; false where one is not measured. A
        /// letter neither font has is, in a TEXT, the big font's question mark where it has one, else the font's; and a letter of
        /// the font after letters of the big font that puts its pen down where it starts is inked where they began too, as
        /// AutoCAD 2021 boxes a TEXT (check F3).
        /// </summary>
        private static bool Drawn(
            DxfTextLine line,
            DxfFont font,
            Big big,
            List<int> numbers,
            List<Letter> drawn,
            double widthFactor,
            double height,
            bool text,
            bool vertical = false
        )
        {
            bool afterBig = false;
            double began = 0.0;
            double beganY = 0.0;
            int k = 0;

            while (k < numbers.Count)
            {
                // A stack is laid out by its own shape, from the font alone.
                if (drawn != null && drawn[k].Stack != null)
                {
                    if (!line.AddStack(drawn[k], big))
                    {
                        return false;
                    }

                    afterBig = false;
                    k++;
                    continue;
                }

                // An MTEXT's ideographic space is a space of its own (check F3: txt and extfont.shx U+3000 and 中 4 high 8.267
                // wide, from the start of the line), which is not measured.
                if (
                    (!text && numbers[k] == 0x3000)
                    || !Pick(font, big, numbers, k, out DxfFont from, out int number, out int taken)
                )
                {
                    return false;
                }

                if (from == null)
                {
                    if (!text)
                    {
                        return false;
                    }

                    from = big.Font.Has('?') ? big.Font : font;
                    number = '?';
                }

                DxfFont.Glyph glyph = from.GlyphOf(number, vertical);

                if (glyph != null && !glyph.IsWhole)
                {
                    return false;
                }

                if (from == big.Font)
                {
                    if (!afterBig)
                    {
                        began = line.Advance;
                        beganY = vertical ? line.AdvanceY : 0.0;
                    }

                    afterBig = true;
                }
                else
                {
                    if (text && afterBig && glyph != null && glyph.InksOrigin)
                    {
                        line.Dot(began, beganY);
                    }

                    afterBig = false;
                }

                // The letter taken last is the one a space is told by: special.shx's "~ " ends in a space, though drawn as one
                // letter; the ideographic space drawn as a space is none (check F3).
                if (drawn == null)
                {
                    line.Add(from, glyph, numbers[k + taken - 1], widthFactor, height);
                }
                else
                {
                    line.Add(
                        from,
                        glyph,
                        numbers[k + taken - 1],
                        drawn[k].Width,
                        drawn[k].Height,
                        TrackOf(drawn, k, k + taken, from),
                        drawn[k].Marks
                    );
                }

                k += taken;
            }

            line.BesideBig();
            return true;
        }

        /// <summary>
        /// The font a letter of words is drawn from beside a big font that is read, and its number there, as AutoCAD 2021 draws
        /// it (check F3), and how many letters it takes; the font null for a letter neither has, and false where it is not
        /// measured. The letter is read as bytes in the big font's code page (ASCII as itself), and drawn:
        /// <list type="bullet">
        /// <item>°, ± and ∅, the signs of %%d, %%p and %%c, from the font where it has them;</item>
        /// <item>a byte that opens a letter of two in the big font, with the next letter's byte, as that letter of the big font
        /// (special.shx's "~!");</item>
        /// <item>a space as the big font's where it has one (extfont.shx's, 9 of 15 wide), else the font's;</item>
        /// <item>another byte alone as the font's letter, else the big font's;</item>
        /// <item>a letter of two bytes as the big font's (中, Ж beside extfont.shx), else the font's (Ж beside gbcbig.shx), and
        /// the ideographic space a space;</item>
        /// <item>a letter the page has not as the font's.</item>
        /// </list>
        /// Not measured: a letter beyond ASCII beside a big font of no code page or a font of shapes, and a byte that opens a
        /// letter of two before one of two bytes.
        /// </summary>
        private static bool Pick(
            DxfFont font,
            Big big,
            List<int> numbers,
            int k,
            out DxfFont from,
            out int number,
            out int taken
        )
        {
            DxfShxFont bigFont = big.Font;
            int c = numbers[k];
            from = null;
            number = c;
            taken = 1;

            // A font of shapes beside a big font is not measured (check F3: times.shx "~!" 4 high beside gbcbig.shx inked a
            // third of a unit higher than its glyphs are read).
            if (!ByUnicode(font) || (c >= 0x80 && big.Page == null))
            {
                return false;
            }

            // °, ± and ∅ are the font's (check F3: txt.shx's degree sign beside gbcbig.shx's A1E3).
            if ((c == 0xB0 || c == 0xB1 || c == 0x2205) && font.GlyphOf(c) != null)
            {
                from = font;
                return true;
            }

            byte[] bytes = BytesOf(big.Page, c);

            if (bytes == null || bytes.Length > 2)
            {
                return false;
            }

            if (bytes.Length == 1 && bigFont.Opens(bytes[0]) && k + 1 < numbers.Count && numbers[k + 1] >= 0)
            {
                byte[] next = BytesOf(big.Page, numbers[k + 1]);

                if (next == null || next.Length != 1)
                {
                    return false;
                }

                taken = 2;
                number = (bytes[0] << 8) | next[0];
                from = bigFont.Has(number) ? bigFont : null;
                return true;
            }

            if (bytes.Length == 1 && bytes[0] == ' ')
            {
                from = bigFont.Has(' ') ? bigFont : font;
                return true;
            }

            // Whatever the big font's ranges: gbcbig.shx's 9DAE (潁), whose 9D its ranges A1 to FE leave out, is drawn (check F3).
            if (bytes.Length == 2 && bigFont.Has((bytes[0] << 8) | bytes[1]))
            {
                from = bigFont;
                number = (bytes[0] << 8) | bytes[1];
                return true;
            }

            if (font.GlyphOf(c) != null)
            {
                from = font;
                return true;
            }

            if (bytes.Length == 1 && bigFont.Has(bytes[0]))
            {
                from = bigFont;
                number = bytes[0];
            }
            else if (c == 0x3000)
            {
                from = bigFont.Has(' ') ? bigFont : font;
                number = ' ';
            }

            return true;
        }

        /// <summary>
        /// Whether the letter at a place of an MTEXT's letters is drawn from the big font beside the font, as <see cref="Pick"/>
        /// says (a letter beyond ASCII of a big font that is read); false where there is no big font or the letter is the
        /// font's.
        /// </summary>
        internal static bool IsBigLetter(DxfFont font, Big big, List<Letter> letters, int at)
        {
            if (big?.Font == null || letters[at].Number < 0)
            {
                return false;
            }

            var numbers = new List<int>(letters.Count - at);

            for (int k = at; k < letters.Count; k++)
            {
                numbers.Add(letters[k].Number);
            }

            return Pick(font, big, numbers, 0, out DxfFont from, out _, out _) && from == big.Font;
        }

        /// <summary>Whether a letter of words is drawn from the big font beside a font, as <see cref="Pick"/> says.</summary>
        internal static bool HasBigLetter(DxfFont font, Big big, string words)
        {
            if (big?.Font == null)
            {
                return false;
            }

            var numbers = new List<int>(words.Length);

            for (int i = 0; i < words.Length; )
            {
                numbers.Add(CodePoint(words, ref i));
            }

            for (int k = 0; k < numbers.Count; )
            {
                if (!Pick(font, big, numbers, k, out DxfFont from, out _, out int taken))
                {
                    return false;
                }

                if (from == big.Font)
                {
                    return true;
                }

                k += Math.Max(taken, 1);
            }

            return false;
        }

        /// <summary>The bytes of a letter in a code page, an ASCII letter its own; none where the page has it not, and null where it is no letter.</summary>
        private static byte[] BytesOf(Encoding page, int c)
        {
            if (c < 0x80)
            {
                return Ascii[c];
            }

            if (page == null || c > 0x10FFFF || (c >= 0xD800 && c <= 0xDFFF))
            {
                return null;
            }

            return page.GetBytes(char.ConvertFromUtf32(c));
        }

        /// <summary>The Unicode number of the letter at a place of words, read on past it, the two halves of a letter beyond U+FFFF taken together.</summary>
        private static int CodePoint(string words, ref int i)
        {
            if (char.IsHighSurrogate(words[i]) && i + 1 < words.Length && char.IsLowSurrogate(words[i + 1]))
            {
                int pair = char.ConvertToUtf32(words[i], words[i + 1]);
                i += 2;
                return pair;
            }

            return words[i++];
        }

        /// <summary>
        /// The words of an MTEXT of one line measured in a font, as AutoCAD 2021 lays them out: plain letters, %%c, %%d and %%p
        /// as a TEXT reads them, the width of the letters set by <c>\W0.7;</c> and their height by <c>\H8;</c> or <c>\H2x;</c>
        /// from where each stands, braces keeping a change within them, <c>\\</c>, <c>\{</c> and <c>\}</c> the letter, and
        /// the codes <see cref="MTextLetters"/> reads besides (check F4). Null for any other code, a new paragraph or line among
        /// them (laid out by <see cref="DxfMTextLayout"/>), letters lined under or over, and a letter the font has not, which
        /// AutoCAD 2021 draws from another
        /// font in an MTEXT (txt "中" 4.335 wide, not the 2 of its question mark); null for a font of shapes where a paragraph
        /// begins with a letter inked left of where it stands, which AutoCAD 2021 measures otherwise than its TEXT (times.shx "A" 3.667 wide, its ink
        /// 3.933), and for a font of shapes beside a big font; and of a TrueType font, null
        /// for a change of width or height, or a brace that takes one back, after the first letter (check F2). Beside a big font that is read, each
        /// letter from the font or the big font as a TEXT draws it (<see cref="Pick"/>), a letter neither has null, and no
        /// letter inked where letters of the big font before it began (check F3: txt and gbcbig "中A" 4 high 5.049 wide, from
        /// 中's ink at 0.529).
        /// </summary>
        internal static DxfTextLine MText(DxfFont font, Big big, string contents, double height)
        {
            // Words lined under or over are not measured for a multileader, which F4 did not check.
            List<Letter> letters = MTextLetters(font, big, contents, height);
            return letters == null || letters.Exists(l => l.Number < 0 || (l.Marks & 3) != 0)
                ? null
                : Measure(font, big, letters, 0, letters.Count, height);
        }

        /// <summary>
        /// A letter of an MTEXT's words, as <see cref="MTextLetters"/> reads it: its number in its font, the width factor and the
        /// height it is drawn at, and whether it is a space it may break at; a number below nought for a new paragraph.
        /// </summary>
        internal readonly struct Letter
        {
            internal Letter(
                int number,
                double width,
                double height,
                double track = 1.0,
                int align = 0,
                int marks = 0,
                int tint = 0,
                StackWords stack = null,
                int color = -1,
                DxfFont font = null,
                double slant = 0.0
            )
            {
                Font = font;
                Slant = slant;
                Color = color;
                Number = number;
                Width = width;
                Height = height;
                Track = track;
                Align = align;
                Marks = marks;
                Tint = tint;
                Stack = stack;
            }

            /// <summary>The words of a stack (<c>\S</c>) where the letter is <see cref="Stacked"/>; null for every other.</summary>
            internal StackWords Stack { get; }

            /// <summary>The font a <c>\f</c> or <c>\F</c> before it names, in the words of a table's cell; null for the text style's.</summary>
            internal DxfFont Font { get; }

            /// <summary>The tangent of the angle its ink is slanted by, of the text style's oblique angle in a table's cell.</summary>
            internal double Slant { get; }

            /// <summary>The number of the letter in its font, <see cref="Paragraph"/> for a new paragraph.</summary>
            internal int Number { get; }

            /// <summary>The width factor it is drawn at.</summary>
            internal double Width { get; }

            /// <summary>The height it is drawn at.</summary>
            internal double Height { get; }

            /// <summary>The factor its pen's move is spread by (<c>\T</c>).</summary>
            internal double Track { get; }

            /// <summary>How it is held in a line of taller letters (<c>\A</c>): 0 on the baseline, 1 at the middle, 2 at the top.</summary>
            internal int Align { get; }

            /// <summary>The lines drawn with it: 1 under it (<c>\L</c>), 2 over it (<c>\O</c>), 4 through it (<c>\K</c>).</summary>
            internal int Marks { get; }

            /// <summary>Which colour of the words it is in, counted from nought for the MTEXT's own, one more at each <c>\C</c> or <c>\c</c>.</summary>
            internal int Tint { get; }

            /// <summary>The colour index (0 to 256) a <c>\C</c> gives it, or the nearest to what a <c>\c</c> gives it (the number read with its lowest byte the red); -1 for the MTEXT's own.</summary>
            internal int Color { get; }

            /// <summary>Whether it begins a new paragraph (<c>\P</c>).</summary>
            internal bool IsParagraph => Number == Paragraph || Number == NewColumn;

            /// <summary>Whether it is a space a line breaks at (U+0020, not the space of <c>\~</c>, which does not break).</summary>
            internal bool IsSpace => Number == ' ';
        }

        /// <summary>
        /// What the words of a table's cell are laid out with beyond an MTEXT's, to measure the room they ask: the fonts that
        /// <c>\f</c> and <c>\F</c> switch to, and the text style's width factor and oblique angle (its tangent).
        /// </summary>
        internal sealed class CellWords
        {
            internal CellWords(DxfFonts fonts, double widthFactor, double slant)
            {
                Fonts = fonts;
                WidthFactor = widthFactor;
                Slant = slant;
            }

            internal DxfFonts Fonts { get; }

            internal double WidthFactor { get; }

            internal double Slant { get; }
        }

        /// <summary>The number <see cref="Letter"/> gives a new paragraph.</summary>
        internal const int Paragraph = -1;

        /// <summary>The number of a column break (<c>\N</c>), a new paragraph too, read where the words are laid out in columns.</summary>
        internal const int NewColumn = -4;

        /// <summary>The number <see cref="Letter"/> gives a stack (<c>\S1/2;</c>), whose words are its <see cref="Letter.Stack"/>.</summary>
        internal const int Stacked = -2;

        /// <summary>
        /// The number <see cref="Letter"/> gives a tab in the words of a table's cell, which moves the pen to the next tab stop;
        /// a tab of an MTEXT elsewhere is a letter of its font, as before.
        /// </summary>
        internal const int CellTab = -3;

        /// <summary>
        /// The number <see cref="Letter"/> gives the %%c of an MTEXT that AutoCAD 2021 draws with a diameter sign of its own,
        /// no letter of any font: in a TrueType font that has no U+2205 and whose family Windows links other fonts to.
        /// </summary>
        internal const int Diameter = -5;

        /// <summary>The words of a stack, <c>\S1/2;</c>: the numerator above, the denominator below, and the sign between them, <c>/</c> for a bar, <c>#</c> for a slash, <c>^</c> for none, nought where the stack has no sign.</summary>
        internal sealed class StackWords
        {
            internal StackWords(string numerator, string denominator, char kind, char separator)
            {
                Separator = separator;
                Numerator = numerator;
                Denominator = denominator;
                Kind = kind;
            }

            /// <summary>The words above.</summary>
            internal string Numerator { get; }

            /// <summary>The words below; none where the stack has no sign.</summary>
            internal string Denominator { get; }

            /// <summary>The sign between them: <c>/</c>, <c>#</c>, <c>^</c>, <c>~</c>, or nought.</summary>
            internal char Kind { get; }

            /// <summary>Of a stack of <c>~</c>, the letter its halves are lined up at, the point of <c>~.</c>; else nought.</summary>
            internal char Separator { get; }
        }

        /// <summary>
        /// The words of a stack as they read without its code, a slash between its halves: <c>+0.2~.-0.1</c>, stacked at the
        /// decimal separator its <c>~</c> names, as <c>+0.2/-0.1</c>, and <c>1^2</c> and <c>1#2</c> as <c>1/2</c>.
        /// </summary>
        internal static string StackWordsRead(string argument)
        {
            for (int k = 0; k < argument.Length; k++)
            {
                char c = argument[k];

                if (c == '\\')
                {
                    k++;
                }
                else if (c == '/' || c == '#' || c == '^')
                {
                    break;
                }
                else if (c == '~')
                {
                    argument = argument.Substring(0, k) + "/" + argument.Substring(Math.Min(argument.Length, k + 2));
                    break;
                }
            }

            return argument.Replace('^', '/').Replace('#', '/');
        }

        /// <summary>
        /// The words of a stack read from a place up to its <c>;</c> (up to the end of the words where it has none): the words
        /// before the first sign (<c>/</c>, <c>#</c>, <c>^</c>, or <c>~</c> and the decimal separator after it) are the
        /// numerator and those after it the denominator, a backslash taking the letter after it as it is, so that <c>\S1\2;</c> is the numerator 12 and no denominator.
        /// </summary>
        private static StackWords ReadStack(string words, int from, out int end)
        {
            var numerator = new StringBuilder();
            var denominator = new StringBuilder();
            StringBuilder now = numerator;
            char kind = '\0';
            char separator = '\0';
            int k = from;

            for (; k < words.Length && words[k] != ';'; k++)
            {
                char c = words[k];

                if (c == '\\' && k + 1 < words.Length)
                {
                    now.Append(words[++k]);
                }
                else if (kind == '\0' && (c == '/' || c == '#' || c == '^'))
                {
                    kind = c;
                    now = denominator;
                }
                else if (kind == '\0' && c == '~')
                {
                    // A ~ with no separator after it is still the sign, and is lost, as AutoCAD 2021 explodes \S+0.2~;.
                    kind = c;
                    separator = k + 1 < words.Length && words[k + 1] != ';' ? words[++k] : '\0';
                    now = denominator;
                }
                else
                {
                    now.Append(c);
                }
            }

            end = k < words.Length ? k + 1 : k;
            return new StackWords(numerator.ToString(), denominator.ToString(), kind, separator);
        }

        /// <summary>The words of one half of a stack measured as a line in a font at the stack's width, height and spread; null where a letter is not measured.</summary>
        internal static DxfTextLine StackLine(DxfFont font, string words, Letter stack, Big big = null)
        {
            var line = new DxfTextLine(font);

            // Beside a big font each letter is drawn from the font or the big font as a line of letters is.
            if (big?.Font != null)
            {
                var letters = new List<Letter>(words.Length);

                for (int i = 0; i < words.Length; )
                {
                    letters.Add(new Letter(CodePoint(words, ref i), stack.Width, stack.Height, stack.Track));
                }

                var numbers = new List<int>(letters.Count);
                letters.ForEach(l => numbers.Add(l.Number));
                return Drawn(line, font, big, numbers, letters, 1.0, stack.Height, true) ? line : null;
            }

            for (int i = 0; i < words.Length; )
            {
                if (!line.Add(NumberOf(font, words, ref i), stack.Width, stack.Height, true, stack.Track))
                {
                    return null;
                }
            }

            return line;
        }

        /// <summary>
        /// The letters of an MTEXT's words, read as <see cref="MText"/> reads them, a new paragraph (<c>\P</c>) a letter of
        /// <see cref="Paragraph"/>, and the space of <c>\~</c>, which does not break a line, the font's U+00A0; and as AutoCAD
        /// 2021 draws them (check F4) the codes that spread the pen's moves (<c>\T1.5;</c>, not of a TrueType font), hold letters
        /// at the middle or top of a line of taller letters (<c>\A1;</c>, <c>\A2;</c>), line them under, over and through
        /// (<c>\L</c>, <c>\O</c>, <c>\K</c> and their ends <c>\l</c>, <c>\o</c>, <c>\k</c>) and colour them (<c>\C1;</c>,
        /// <c>\c255;</c>), which changes no place. Null where they are not measured, as <see cref="MText"/> says, and for slanted
        /// letters (<c>\Q</c>), which AutoCAD 2021 boxes otherwise in an MTEXT than in a TEXT (check F4: txt "\Q12;A/B jig" and
        /// three lines more, 45 wide, 27.758 wide, not the 27.900 of letters slanted as a TEXT's), a font switch (<c>\f</c>,
        /// <c>\F</c>), a stack (<c>\S</c>) unless <paramref name="stacks"/> asks for it, a paragraph's indents and tabs
        /// (<c>\p</c>), a column break (<c>\N</c>) and any other code. Asked for, a stack is one letter of
        /// <see cref="Stacked"/> that <see cref="DxfStackShape"/> lays out as AutoCAD 2021 explodes it, in any font measured,
        /// beside a big font or not, lined under, over or through or not.
        /// <para>
        /// Given <paramref name="cell"/>, the words of a table's cell are read as AutoCAD 2021 measures them for the row it
        /// grows: at the style's width factor and oblique angle, <c>\W1.2x;</c> times the width, a font switched to by
        /// <c>\f</c> and <c>\F</c>, tabs, and a TrueType font's width or height changed inside the words, set on from the pen and
        /// not from the ink of the letters before (some thousandths off AutoCAD).
        /// </para>
        /// <para>
        /// Asked for <paramref name="changes"/>, as the MTEXT's own size is measured, a TrueType font's width or height changed
        /// inside the words is measured too, the letters after the change set on from where the ink before them ends: AutoCAD
        /// 2021's sizes of 320 MTEXTs of \H and \S came out to 0.001. Not measured even so: a group of braces that changes
        /// the height and holds no letter, a stack of a TrueType font with nothing above its line, and any stack of an SHX
        /// font.
        /// </para>
        /// </summary>
        internal static List<Letter> MTextLetters(
            DxfFont font,
            Big big,
            string contents,
            double height,
            bool stacks = false,
            CellWords cell = null,
            bool columns = false,
            DxfFonts fonts = null,
            bool slants = false,
            bool changes = false
        )
        {
            DxfFont style = font;
            fonts = cell?.Fonts ?? fonts;

            bool drawn = big?.Font != null;

            // A font of shapes beside a big font is not measured.
            if (drawn && !ByUnicode(font))
            {
                return null;
            }

            // A multibyte code beside a big font is drawn from another font (check F3: chineset.shx "\M+5D6D0" 4 high 4.335
            // wide, not its own 中), and is not measured.
            if (
                drawn
                && (
                    contents.IndexOf("\\M+", StringComparison.Ordinal) >= 0
                    || contents.IndexOf("\\m+", StringComparison.Ordinal) >= 0
                )
            )
            {
                return null;
            }

            string words = DxfReader.Decode(DxfReader.Carets(contents), true);
            var letters = new List<Letter>(words.Length);
            var kept = new Stack<Letter>();
            double width = cell?.WidthFactor ?? 1.0;
            double slant = cell?.Slant ?? 0.0;
            DxfFont other = null;
            DxfFont main = font;
            double high = height;
            double track = 1.0;
            int align = 0;
            int marks = 0;
            int tint = 0;
            int tints = 0;
            int color = -1;
            int i = 0;

            while (i < words.Length)
            {
                char c = words[i];
                int number;

                // A change of the letters' width or height after a letter of TrueType is not measured: AutoCAD 2021 sets the
                // letters after it on from the ink of those before (check F2), Arial "A\H2x;BC" 4 high 18.819 wide, not 18.810.
                if (
                    (
                        (c == '}' && kept.Count > 0 && (kept.Peek().Width != width || kept.Peek().Height != high))
                        || (c == '\\' && i + 1 < words.Length && (words[i + 1] == 'W' || words[i + 1] == 'H'))
                    )
                    && letters.Count > 0
                    && font is DxfTrueTypeFont
                    && cell == null
                    && !changes
                )
                {
                    return null;
                }

                if (c == '{')
                {
                    // Its number is how many letters stand before the group.
                    kept.Push(
                        new Letter(letters.Count, width, high, track, align, marks, tint, null, color, other, slant)
                    );
                    i++;
                    continue;
                }

                if (c == '}')
                {
                    if (kept.Count > 0)
                    {
                        Letter was = kept.Pop();

                        // AutoCAD 2021 counts the height of a group with no letter in it: "{\H4;}t" is 4 high. Not measured.
                        if (changes && font is DxfTrueTypeFont && was.Height != high && was.Number == letters.Count)
                        {
                            return null;
                        }

                        width = was.Width;
                        high = was.Height;
                        track = was.Track;
                        align = was.Align;
                        marks = was.Marks;
                        tint = was.Tint;
                        color = was.Color;
                        slant = was.Slant;
                        other = was.Font;
                        font = other ?? main;
                    }

                    i++;
                    continue;
                }

                if (c == '\\')
                {
                    char code = i + 1 < words.Length ? words[i + 1] : '\0';

                    if (code == '\\' || code == '{' || code == '}')
                    {
                        number = NumberOf(font, code);
                        i += 2;
                    }
                    else if (code == 'P')
                    {
                        number = Paragraph;
                        marks = (marks & 4) != 0 ? marks | 8 : marks;
                        i += 2;
                    }
                    else if (code == 'N' && columns)
                    {
                        number = NewColumn;
                        marks = (marks & 4) != 0 ? marks | 8 : marks;
                        i += 2;
                    }
                    else if (code == '~')
                    {
                        number = 0xA0;
                        i += 2;
                    }
                    else if (code == 'W' || code == 'H' || code == 'T' || code == 'A')
                    {
                        // A TrueType font is spread by its average width (DxfTextLine.Add), which one of no OS/2 table has not.
                        if (code == 'T' && font is DxfTrueTypeFont plain && double.IsNaN(plain.AverageWidth))
                        {
                            return null;
                        }

                        int end = words.IndexOf(';', i);
                        string value = end < 0 ? string.Empty : words.Substring(i + 2, end - i - 2).Trim();
                        bool times =
                            (code == 'H' || code == 'T' || (code == 'W' && cell != null))
                            && value.EndsWith("x", StringComparison.OrdinalIgnoreCase);

                        if (
                            !Numbers.TryRead(times ? value.Substring(0, value.Length - 1) : value, out double v)
                            || !Guard.IsFinite(v)
                            || !(v > 0.0 || (code == 'A' && v == 0.0))
                        )
                        {
                            return null;
                        }

                        if (code == 'W')
                        {
                            width = times ? width * v : v;
                        }
                        else if (code == 'H')
                        {
                            double next = times ? high * v : v;

                            if (!Guard.IsFinite(next) || !(next > 0.0))
                            {
                                return null;
                            }

                            high = next;
                        }
                        else if (code == 'T')
                        {
                            // AutoCAD 2021 keeps the tracking between 0.75 and 4, whatever the words ask for; one written with
                            // an x multiplies the tracking there is, 1.2 and then 0.8x being 0.96.
                            track = Math.Min(4.0, Math.Max(0.75, times ? track * v : v));
                        }
                        else if (v == 0.0 || v == 1.0 || v == 2.0)
                        {
                            align = (int)v;
                        }
                        else
                        {
                            return null;
                        }

                        i = end + 1;
                        continue;
                    }
                    else if (code == 'Q' && slants && cell == null && !drawn)
                    {
                        // The slant of the letters in degrees, in place of the style's.
                        int end = words.IndexOf(';', i);

                        if (
                            end < 0
                            || !Numbers.TryRead(words.Substring(i + 2, end - i - 2).Trim(), out double degrees)
                            || !(Math.Abs(degrees) <= 85.0)
                        )
                        {
                            return null;
                        }

                        slant = Math.Tan(degrees * (Math.PI / 180.0));
                        i = end + 1;
                        continue;
                    }
                    else if (code == 'C' || code == 'c')
                    {
                        // A colour changes no place, but begins a run of its own (check F4); its value is passed over.
                        int end = words.IndexOf(';', i);

                        if (end < 0)
                        {
                            return null;
                        }

                        tint = ++tints;

                        // The colour index of a \C; of a \c the nearest index to the colour, the number read with its lowest byte the red
                        // (16711680 is blue, index 5), as AutoCAD 2021 writes the TEXT of the run.
                        color = -1;

                        if (
                            int.TryParse(
                                words.Substring(i + 2, end - i - 2).Trim(),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int value
                            )
                        )
                        {
                            if (code == 'C')
                            {
                                color = value >= 0 && value <= 256 ? value : -1;
                            }
                            else if (value >= 0 && value <= 0xFFFFFF)
                            {
                                color = DxfColor
                                    .FromRgb((byte)value, (byte)(value >> 8), (byte)(value >> 16))
                                    .ColorIndex;
                            }
                        }

                        i = end + 1;
                        continue;
                    }
                    else if ("LlOoKk".IndexOf(code) >= 0)
                    {
                        int mark =
                            code == 'L' || code == 'l' ? 1
                            : code == 'O' || code == 'o' ? 2
                            : 4;
                        marks = char.IsUpper(code) ? marks | mark : marks & ~(mark == 4 ? 12 : mark);
                        i += 2;
                        continue;
                    }
                    else if ((code == 'f' || code == 'F') && fonts != null)
                    {
                        int end = words.IndexOf(';', i);

                        // Beside a big font, whose letters are drawn from the style's fonts, a change of font is not measured.
                        if (end < 0 || (drawn && cell == null))
                        {
                            return null;
                        }

                        string[] named = words.Substring(i + 2, end - i - 2).Split('|');
                        other =
                            code == 'F'
                                ? fonts.Find(named[0])
                                : fonts.Face(named[0], named.Contains("b1"), named.Contains("i1"));

                        if (other == null || !ByUnicode(other) || (other is DxfShxFont big1 && big1.IsBig))
                        {
                            return null;
                        }

                        font = other;

                        // The text style's own font named again begins no run, as AutoCAD 2021 explodes it.
                        other = ReferenceEquals(other, style) ? null : other;
                        i = end + 1;
                        continue;
                    }
                    else if (code == 'S' && stacks)
                    {
                        // A stack spread in a TrueType font is not measured.
                        if (track != 1.0 && font is DxfTrueTypeFont)
                        {
                            return null;
                        }

                        StackWords stack = ReadStack(words, i + 2, out int stackEnd);

                        // The size of an MTEXT is told of a TrueType stack alone: of SHX fonts the stacks laid here are not AutoCAD
                        // 2021's size ("\S1#2;" 6 high in romans.shx is 7.43 wide there, 9.71 here). One with nothing above is
                        // boxed otherwise by AutoCAD too (arial "a\S^2;" 2.786 wide, not 2.778).
                        if (changes && (!(font is DxfTrueTypeFont) || stack.Numerator.Length == 0))
                        {
                            return null;
                        }

                        letters.Add(
                            new Letter(Stacked, width, high, track, align, marks, tint, stack, color, other, slant)
                        );
                        i = stackEnd;
                        continue;
                    }
                    else
                    {
                        return null;
                    }
                }
                else if (c == '%' && i + 2 < words.Length && words[i + 1] == '%' && "cdpCDP".IndexOf(words[i + 2]) >= 0)
                {
                    number = Sign(font, char.ToLowerInvariant(words[i + 2]));
                    i += 3;
                }
                else if (c == '\n')
                {
                    // A line feed in the words (^J), as AutoCAD 2021 writes between the paragraphs of some MTEXTs, is a new paragraph.
                    number = Paragraph;
                    marks = (marks & 4) != 0 ? marks | 8 : marks;
                    i++;
                }
                else if (c == '\t' && cell != null)
                {
                    number = CellTab;
                    i++;
                }
                else if (c == '\r')
                {
                    return null;
                }
                else
                {
                    number = NumberOf(font, words, ref i);
                }

                letters.Add(new Letter(number, width, high, track, align, marks, tint, null, color, other, slant));
            }

            // Of a font of shapes, a paragraph that begins with a letter inked left of where it stands is not measured:
            // times.shx draws "A" from 0.667 left of it at a height of 10, and AutoCAD 2021 gave that MTEXT 9.167, not the
            // 9.833 of its ink. Others (symap, iso, gdt, Roman, script, gbenor) it measured as their TEXT is inked.
            if (!ByUnicode(font))
            {
                // Nor letters of two heights: script.shx "{\H2x;A}B" 10 high AutoCAD 2021 gave 40.1, its ink 35.5.
                if (letters.Exists(l => l.Number >= 0 && l.Height != letters[0].Height))
                {
                    return null;
                }

                for (int k = 0; k < letters.Count; k++)
                {
                    if (
                        letters[k].Number >= 0
                        && (k == 0 || letters[k - 1].Number < 0)
                        && Measure(font, big, letters, k, k + 1, height)?.InkLeft < -1E-9 * height
                    )
                    {
                        return null;
                    }
                }
            }

            return letters;
        }

        /// <summary>
        /// The letters of an MTEXT from one place up to another measured as a line in a font, each from the font or the big
        /// font beside it as <see cref="MText"/> says; null where one is not measured. A new paragraph among them is not.
        /// </summary>
        internal static DxfTextLine Measure(
            DxfFont font,
            Big big,
            List<Letter> letters,
            int from,
            int to,
            double height
        )
        {
            var line = new DxfTextLine(font);

            if (big?.Font == null)
            {
                for (int k = from; k < to; k++)
                {
                    Letter letter = letters[k];

                    // A stack and what follows it are placed by DxfMTextLayout. The looks are compared only where a new run
                    // could be told: after a letter inked past its pen, or for a tracked letter. The diameter sign AutoCAD draws
                    // itself, and letters of Hebrew or Arabic, are runs apart from the other letters on either side.
                    if (
                        k > from
                        && letter.Stack == null
                        && letters[k - 1].Stack == null
                        && (
                            (letter.Track != 1.0 || line.PastPen)
                                && !DxfMTextLayout.SameLook(letters[k - 1], letter, false)
                            || line.PastPen
                                && letter.Number != ' '
                                && KindOf(letter.Number) != KindOf(letters[k - 1].Number)
                        )
                    )
                    {
                        line.NewRun();
                    }

                    // A space of another look or font than the letter before it is not of its run.
                    if (
                        k > from
                        && letter.Number == ' '
                        && (
                            !ReferenceEquals(letters[k - 1].Font, letter.Font)
                            || !DxfMTextLayout.SameLook(letters[k - 1], letter, false)
                        )
                    )
                    {
                        line.EndRun();
                    }

                    // A tab is read for a table's cell alone; its stops are every four heights of the MTEXT.
                    if (letter.Number == CellTab)
                    {
                        line.Tab(4.0 * height, letter.Height);
                        continue;
                    }

                    if (letter.Font != null && letter.Stack == null)
                    {
                        DxfFont.Glyph glyph =
                            letter.Number == Diameter
                                ? (letter.Font as DxfTrueTypeFont)?.OwnDiameter()
                                : letter.Font.GlyphOf(letter.Number);

                        if (glyph == null)
                        {
                            return null;
                        }

                        line.Add(
                            letter.Font,
                            glyph,
                            letter.Number,
                            letter.Width,
                            letter.Height,
                            TrackOf(letters, k, k + 1, letter.Font),
                            letter.Marks,
                            letter.Slant
                        );
                    }
                    else if (
                        letter.Stack != null
                            ? !line.AddStack(letter)
                            : !line.Add(
                                letter.Number,
                                letter.Width,
                                letter.Height,
                                true,
                                TrackOf(letters, k, k + 1, font),
                                letter.Marks,
                                letter.Slant
                            )
                    )
                    {
                        return null;
                    }
                }

                return line;
            }

            // Beside a big font a switch of fonts is not measured.
            if (letters.FindIndex(from, to - from, l => l.Font != null) >= 0)
            {
                return null;
            }

            var numbers = new List<int>(to - from);
            List<Letter> drawn = letters.GetRange(from, to - from);

            for (int k = from; k < to; k++)
            {
                numbers.Add(letters[k].Number);
            }

            return Drawn(line, font, big, numbers, drawn, 1.0, height, false) ? line : null;
        }

        // The kinds of letters AutoCAD 2021 draws in runs apart: its own diameter sign, those of Hebrew or Arabic, the others.
        private static int KindOf(int number) =>
            number == Diameter ? 1
            : DxfTextLine.IsRightToLeft(number) ? 2
            : 0;

        // What letter k of a line's letters is spread by. AutoCAD 2021 spreads a letter of a font of shapes that is drawn in
        // under 1 by 1 where the next letter's spread is another: AB{\T0.8;CD}EF in txt.shx 100 high is 546.67 wide, not
        // the 526.67 of C and D both drawn in, and A{\T0.8;B}C{\T0.8;D}E is 466.67 wide, as if none were. A TrueType
        // font's letters keep their own, and so does a letter drawn out. The next letter may be past the letters measured:
        // a line is laid out run by run, each placed where the letters before it end.
        private static double TrackOf(List<Letter> letters, int k, int next, DxfFont font)
        {
            double track = letters[k].Track;
            return
                track < 1.0
                && font is DxfShxFont
                && next < letters.Count
                && !letters[next].IsParagraph
                && Math.Abs(letters[next].Track - track) > 1E-12
                ? 1.0
                : track;
        }

        /// <summary>The number of a sign of %%c, %%d or %%p in a font: U+2205, U+00B0 and U+00B1 of a unifont, 129, 127 and 128 of a font of shapes, and of a TrueType font U+2205 where it has one and U+00D8 where it has not, as AutoCAD 2021 draws them (checks F1a and F2: Arial's U+00D8, isocpeur.ttf's U+2205).</summary>
        private static int Sign(DxfFont font, char code, bool text = false)
        {
            bool unicode = ByUnicode(font);

            switch (code)
            {
                case 'c':
                    return
                        font is DxfTrueTypeFont face && (text ? face.TextGlyphOf(0x2205) : face.GlyphOf(0x2205)) == null
                        ? !text && face.IsLinked
                            ? Diameter
                            : 0xD8
                        : unicode
                            ? 0x2205
                            : 129;
                case 'd':
                    return unicode ? 0xB0 : 127;
                default:
                    return unicode ? 0xB1 : 128;
            }
        }

        /// <summary>Whether a font's letters are numbered by Unicode: a TrueType font's and a unifont's, not those of a font of shapes, by their bytes.</summary>
        private static bool ByUnicode(DxfFont font) => !(font is DxfShxFont shx) || shx.IsUnifont;

        /// <summary>The number of the letter at a place of words, read on past it: its Unicode number in a unifont, the two halves of a letter beyond U+FFFF taken together; its byte in a font of shapes, a question mark beyond a byte.</summary>
        private static int NumberOf(DxfFont font, string words, ref int i)
        {
            if (char.IsHighSurrogate(words[i]) && i + 1 < words.Length && char.IsLowSurrogate(words[i + 1]))
            {
                int pair = char.ConvertToUtf32(words[i], words[i + 1]);
                i += 2;
                return ByUnicode(font) ? pair : '?';
            }

            return NumberOf(font, words[i++]);
        }

        private static int NumberOf(DxfFont font, char c) => ByUnicode(font) || c < 256 ? c : '?';

        #endregion
    }
}
