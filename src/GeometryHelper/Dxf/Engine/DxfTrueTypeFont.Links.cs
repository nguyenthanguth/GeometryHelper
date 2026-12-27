using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace GeometryHelper.Dxf
{
    // The letters of a TEXT a face has not that Windows draws from a font linked to it: those of the SystemLink list of its family,
    // the first that has the letter, at the same em. AutoCAD 2021 measures and draws them so: the diameter sign of %%c in
    // tahoma.ttf is MS UI Gothic's, 68.77 wide and 60.17 high at 100, where arial.ttf, of no list, takes its Ø; and Tahoma's
    // U+4E2D is MS UI Gothic's, 137.54 wide.
    internal sealed partial class DxfTrueTypeFont
    {
        private const string LinkKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontLink\SystemLink";

        // The lists of linked fonts by family, and the linked faces read once for all drawings, by file and face name.
        private static readonly Dictionary<string, string[]> Lists = new Dictionary<string, string[]>(
            StringComparer.OrdinalIgnoreCase
        );
        private static readonly Dictionary<string, DxfTrueTypeFont> LinkedFaces = new Dictionary<
            string,
            DxfTrueTypeFont
        >(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<int, Glyph> _linked = new Dictionary<int, Glyph>();

        /// <summary>Whether Windows links other fonts to the font's family: it has a <c>SystemLink</c> list.</summary>
        internal bool IsLinked => !_symbol && _families.Length > 0 && LinksOf(TypeFace).Length > 0;

        // The diameter sign AutoCAD 2021 draws for an MTEXT, the same beside every linked font, in units of its own: those of
        // its capital height, the pen's move, the left and right of its ink and the average width tracking spreads it by; for a
        // regular, bold, italic and bold italic face (macStyle 0 to 3).
        private static readonly int[][] DiameterSigns =
        {
            new[] { 1320, 1188, 132, 1056, 1001 },
            new[] { 1334, 1189, 129, 1076, 1002 },
            new[] { 1320, 1230, 331, 1255, 871 },
            new[] { 1334, 1231, 324, 1271, 872 },
        };

        /// <summary>
        /// The diameter sign AutoCAD 2021 draws for the %%c of an MTEXT in a linked font with no U+2205, in this font's units:
        /// of a regular face inked from 0.1 to 0.8 of the height of its A and moving the pen on 0.9 of it, so that in Tahoma,
        /// Segoe UI and Microsoft Sans Serif "%%c" is 70 wide at 100 and "%%c%%c" 160; a bold one's is 70.99 wide, and that of
        /// an italic face inked from 25.08 to 95.08.
        /// </summary>
        internal Glyph OwnDiameter()
        {
            int[] sign = DiameterSigns[_style & 3];
            double unit = (double)Above / sign[0];
            return new Glyph(sign[1] * unit, new[] { sign[2] * unit, sign[3] * unit }, new[] { 0.0, (double)Above });
        }

        /// <summary>
        /// What tracking (\T) spreads <see cref="OwnDiameter"/> by: its average width in units of its own, and one of those
        /// units in this font's.
        /// </summary>
        internal void OwnDiameterSpread(out double average, out double unit)
        {
            int[] sign = DiameterSigns[_style & 3];
            average = sign[4];
            unit = (double)Above / sign[0];
        }

        /// <summary>
        /// The letter a TEXT draws for a Unicode number: the font's own (<see cref="GlyphOf(int)"/>), or, where it has none of
        /// a symbol or a letter of Chinese or Japanese, that of the first font Windows links to its family that has it, at the
        /// same em; null where neither has it. An MTEXT does not take it: AutoCAD 2021 draws an MTEXT's missing letters by
        /// other rules, which are not measured.
        /// </summary>
        internal Glyph TextGlyphOf(int number)
        {
            Glyph own = GlyphOf(number);

            if (own != null || _em <= 0 || !IsLinkedFor(number))
            {
                return own;
            }

            lock (_linked)
            {
                if (!_linked.TryGetValue(number, out Glyph glyph))
                {
                    glyph = TryLinked(number, out DxfTrueTypeFont face, out int index) ? Scaled(face, index) : null;
                    _linked.Add(number, glyph);
                }

                return glyph;
            }
        }

        /// <summary>
        /// The linked face a TEXT takes a letter from, for a program that draws the letter <see cref="TextGlyphOf(int)"/>
        /// measures: <see cref="OutlineOf(int)"/> and <see cref="TypeFace"/> of it give what is drawn. Null where the letter is
        /// this font's own, or none is taken. The size is what the face's units are multiplied by to be this font's: the
        /// diameter sign of tahoma.ttf is MS UI Gothic's, of 2048 units to its 256, at 8.
        /// </summary>
        internal DxfTrueTypeFont LinkedTextFaceOf(int number, out double size)
        {
            size = 1.0;

            if (
                GlyphOf(number) != null
                || TextGlyphOf(number) == null
                || !TryLinked(number, out DxfTrueTypeFont face, out _)
            )
            {
                return null;
            }

            size = (double)_em / face._em;
            return face;
        }

        // The letters AutoCAD 2021 was measured to take from a linked font: symbols, the ideographs and kana of Chinese and
        // Japanese and their full-width forms. It draws Thai, Hebrew and Tahoma's Korean, the bracketed Korean of U+3200 to
        // U+327F among it, from other fonts than the list's.
        private static bool IsLinkedFor(int number) =>
            (number >= 0x2000 && number <= 0x2BFF)
            || (number >= 0x2E80 && number <= 0x312F)
            || (number >= 0x3190 && number <= 0x31FF)
            || (number >= 0x3280 && number <= 0x9FFF)
            || (number >= 0xF900 && number <= 0xFAFF)
            || (number >= 0xFF00 && number <= 0xFF60);

        /// <summary>
        /// The first face linked to this one's family that has a letter of a number, and the letter's index in it; false
        /// where the family has no list, or none of its fonts has the letter.
        /// </summary>
        private bool TryLinked(int number, out DxfTrueTypeFont face, out int index)
        {
            face = null;
            index = 0;

            if (_symbol || _families.Length == 0)
            {
                return false;
            }

            string[] list = LinksOf(TypeFace);

            // A list that opens with a scaled entry, as Ebrima's and Segoe UI Light's, is not followed: AutoCAD 2021 draws
            // those letters at another size (the diameter sign of ebrima.ttf 143.17 wide at 100, not 142.82; its U+4E2D
            // 149.93, not 142.82), by a rule not measured, so the text stays where it was read.
            if (list.Length > 0 && list[0].Split(',').Length > 2)
            {
                return false;
            }

            foreach (string entry in list)
            {
                DxfTrueTypeFont linked = LinkedFace(entry);
                int found = linked == null ? 0 : linked.IndexOf(number);

                if (found > 0)
                {
                    // AutoCAD 2021 draws these at another size or from elsewhere, by rules not measured: a letter of a scaled
                    // entry (Segoe UI's U+8BF4, of its "MSJH.TTC,...,128,96", 149.93 wide at 100, not 142.82), one of a face
                    // whose line is not as high as its em (Segoe UI's U+2023, of its linked tahoma.ttf, 53.77 wide, not 64.92),
                    // and a symbol as wide as the linked font's em (Tahoma's U+2605 94.43 wide, not MS UI Gothic's 137.54).
                    if (
                        entry.Split(',').Length > 2
                        || linked._cell > linked._em
                        || (number < 0x2E80 && linked.Letter(found).Advance >= linked._em)
                    )
                    {
                        return false;
                    }

                    face = linked;
                    index = found;
                    return true;
                }
            }

            return false;
        }

        /// <summary>A letter of a linked face in this font's units, its em made this one's.</summary>
        private Glyph Scaled(DxfTrueTypeFont face, int index)
        {
            Glyph glyph = face.Letter(index);
            double scale = (double)_em / face._em;
            double[] xs = Times(glyph.Xs, scale);

            // A bold face's letter from a linked face that is not bold is emboldened as AutoCAD 2021 draws it, a unit of this
            // font wider (Tahoma Bold's diameter sign 68.838 wide at 100, not 68.771).
            int bold = (_style & 1) != 0 && (face._style & 1) == 0 ? 1 : 0;

            if (xs.Length > 0)
            {
                xs[xs.Length - 1] += bold;
            }

            return new Glyph(glyph.Advance * scale + bold, xs, Times(glyph.Ys, scale));
        }

        private static double[] Times(double[] values, double scale)
        {
            var scaled = new double[values.Length];

            for (int i = 0; i < values.Length; i++)
            {
                scaled[i] = values[i] * scale;
            }

            return scaled;
        }

        /// <summary>The entries of a family's list of linked fonts, each "file,face name" and a scaling Windows may give, in order; none where the registry has no list.</summary>
        private static string[] LinksOf(string family)
        {
            lock (Lists)
            {
                if (!Lists.TryGetValue(family, out string[] list))
                {
                    list = ReadLinks(family);
                    Lists.Add(family, list);
                }

                return list;
            }
        }

        private static string[] ReadLinks(string family)
        {
            // HKEY_LOCAL_MACHINE, and a value of strings (REG_MULTI_SZ) alone.
            var machine = new UIntPtr(0x80000002u);
            const uint OfStrings = 0x20;

            try
            {
                uint size = 0;

                if (
                    RegGetValue(machine, LinkKey, family, OfStrings, IntPtr.Zero, null, ref size) != 0
                    || size < 2
                    || size > 1 << 16
                )
                {
                    return new string[0];
                }

                var data = new char[size / 2];

                return RegGetValue(machine, LinkKey, family, OfStrings, IntPtr.Zero, data, ref size) != 0
                    ? new string[0]
                    : new string(data).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                // No Windows registry: no fonts are linked.
                return new string[0];
            }
        }

        [DllImport("advapi32.dll", EntryPoint = "RegGetValueW", CharSet = CharSet.Unicode)]
        private static extern int RegGetValue(
            UIntPtr key,
            string subKey,
            string value,
            uint flags,
            IntPtr type,
            [Out] char[] data,
            ref uint size
        );

        /// <summary>The face an entry of a list names, its file in the folder of Windows' fonts; null where it is not there or is not read.</summary>
        private static DxfTrueTypeFont LinkedFace(string entry)
        {
            string[] parts = entry.Split(',');
            string file = parts[0].Trim();
            string name = parts.Length > 1 ? parts[1].Trim() : string.Empty;
            string key = file + "," + name;

            lock (LinkedFaces)
            {
                if (LinkedFaces.TryGetValue(key, out DxfTrueTypeFont face))
                {
                    return face;
                }

                try
                {
                    string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file);

                    if (File.Exists(path))
                    {
                        List<(string[] Families, int Style)> faces = ReadNames(path);
                        int at = faces.FindIndex(f =>
                            f.Families != null
                            && Array.Exists(f.Families, family =>
                                string.Equals(family, name, StringComparison.OrdinalIgnoreCase)
                            )
                        );
                        face = Read(File.ReadAllBytes(path), Math.Max(0, at));
                    }
                }
                catch (Exception e)
                    when (e is IOException
                        || e is UnauthorizedAccessException
                        || e is System.Security.SecurityException
                        || e is ArgumentException
                    )
                {
                    GeometryHelperLog.Warn("DxfTrueTypeFont: the linked font " + file + " could not be read.", e);
                }

                LinkedFaces.Add(key, face);
                return face;
            }
        }
    }
}
