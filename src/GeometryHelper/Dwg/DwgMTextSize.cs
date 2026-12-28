using System;
using System.Collections.Generic;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Export;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// The extents a DWG gives an MTEXT, its groups 42 and 43, which no DXF holds: kept beside the drawing read from it, by
    /// handle, and written into a DWG again while what they measure is as it was: the words, their height, the MTEXT's widths,
    /// line spacing, text style and columns, and the style's font, width factor and slant.
    /// </summary>
    internal sealed class DwgMTextSize
    {
        private readonly byte[] _words;
        private readonly Func<byte[], string> _decode;
        private readonly double _textHeight;
        private readonly double _width;
        private readonly double _definedHeight;

        /// <summary>Makes the size of an MTEXT of the words, as the file holds them, and the numbers read of it.</summary>
        /// <param name="read">The height and the width of the extents, the MTEXT's width, its height of letters and its defined height.</param>
        /// <param name="words">The words as the file holds them.</param>
        /// <param name="decode">Reads them as the drawing's text.</param>
        internal DwgMTextSize(double[] read, byte[] words, Func<byte[], string> decode)
        {
            ExtentsHeight = read[0];
            ExtentsWidth = read[1];
            _width = read[2];
            _textHeight = read[3];
            _definedHeight = read[4];
            _words = words;
            _decode = decode;
        }

        private DwgMTextSize() { }

        /// <summary>
        /// What is kept of a table of a DWG before R2010 whose record says its title is shown (bit 1 of its overrides, of value
        /// 0): AutoCAD 2021 shows the title of such a DWG over a table style that leaves titles out, and no DXF holds that, as
        /// AutoCAD's own DXF of the drawing, opened, leaves it out.
        /// </summary>
        internal static DwgMTextSize ShownTitle() => new DwgMTextSize { TitleShown = true };

        /// <summary>Whether the entry is <see cref="ShownTitle"/>'s, of a table and of no MTEXT.</summary>
        internal bool TitleShown { get; private set; }

        /// <summary>The height of the words, group 43.</summary>
        internal double ExtentsHeight { get; }

        /// <summary>The width of the words, group 42.</summary>
        internal double ExtentsWidth { get; }

        /// <summary>The line spacing style (73) and factor (44) read; null where they are not known.</summary>
        internal (int Style, double Factor)? Spacing { get; set; }

        /// <summary>The handle of the text style read, and what of it measures the words (<see cref="LookOf"/>); null where not known.</summary>
        internal (ulong Handle, string Look)? Style { get; set; }

        /// <summary>Whether the MTEXT read is in columns.</summary>
        internal bool InColumns { get; set; }

        /// <summary>Its columns as <see cref="ColumnsOf"/> gives them, empty for an MTEXT of none; null where not known.</summary>
        internal string Columns { get; private set; }

        /// <summary>
        /// Takes from the drawing just read what the sizes do not hold: the look of each MTEXT's text style and, of one in
        /// columns, its columns.
        /// </summary>
        internal static void Keep(DxfDatabase database, Dictionary<ulong, DwgMTextSize> sizes)
        {
            if (sizes == null)
            {
                return;
            }

            Dictionary<ulong, string> looks = Looks(database);

            foreach (KeyValuePair<ulong, DwgMTextSize> one in sizes)
            {
                DwgMTextSize size = one.Value;

                if (size.Style is (ulong style, _))
                {
                    size.Style = looks.TryGetValue(style, out string look) ? (style, look) : ((ulong, string)?)null;
                }

                size.Columns = size.InColumns ? ColumnsOf(MTextOf(database, one.Key)) : string.Empty;
            }
        }

        /// <summary>The look of each text style of the drawing, by its handle.</summary>
        internal static Dictionary<ulong, string> Looks(DxfDatabase database)
        {
            var looks = new Dictionary<ulong, string>();

            foreach (DxfSymbolTableRecord record in database.TextStyleTable)
            {
                if (
                    record is DxfTextStyleTableRecord style
                    && ulong.TryParse(style.Handle, System.Globalization.NumberStyles.HexNumber, null, out ulong handle)
                )
                {
                    looks[handle] = LookOf(style);
                }
            }

            return looks;
        }

        // What of a text style measures the words set in it.
        private static string LookOf(DxfTextStyleTableRecord style) =>
            string.Join(
                "\n",
                style.FileName,
                style.BigFontFileName,
                Numbers.Exact(style.XScale),
                Numbers.Exact(style.ObliquingAngle),
                style.IsVertical ? "vertical" : string.Empty,
                style.Font.ToString()
            );

        /// <summary>The MTEXT of a handle, or the words of an attribute of several lines of it; null where there is none.</summary>
        internal static DxfMText MTextOf(DxfDatabase database, ulong handle)
        {
            DxfEntity entity = database?.EntityByHandle(
                handle.ToString("X", System.Globalization.CultureInfo.InvariantCulture)
            );
            return entity as DxfMText
                ?? (entity as DxfAttributeReference)?.MTextAttribute
                ?? (entity as DxfAttributeDefinition)?.MTextAttributeDefinition;
        }

        /// <summary>The columns of an MTEXT, their widths, heights and order; empty for one of none.</summary>
        internal static string ColumnsOf(DxfMText text)
        {
            if (text == null || text.ColumnType == DxfColumnType.NoColumns)
            {
                return string.Empty;
            }

            var columns = new StringBuilder();
            columns
                .Append((int)text.ColumnType)
                .Append(' ')
                .Append(text.ColumnCount)
                .Append(' ')
                .Append(Numbers.Exact(text.ColumnWidth))
                .Append(' ')
                .Append(Numbers.Exact(text.ColumnGutterWidth))
                .Append(' ')
                .Append(Numbers.Exact(text.Height))
                .Append(text.ColumnAutoHeight ? " auto" : " manual")
                .Append(text.ColumnFlowReversed ? " reversed" : string.Empty);

            for (int i = 0; i < text.ColumnCount; i++)
            {
                columns.Append(' ').Append(Numbers.Exact(text.GetColumnHeight(i)));
            }

            return columns.ToString();
        }

        /// <summary>Whether an MTEXT of these words, height of letters and, where given, width and defined height is the one read.</summary>
        internal bool IsOf(string words, double textHeight, double? width, double? definedHeight)
        {
            double slack = Tolerance.Default.EqualPoint;
            return Math.Abs(textHeight - _textHeight) <= slack
                && (width == null || Math.Abs(width.Value - _width) <= slack)
                && (definedHeight == null || Math.Abs(definedHeight.Value - _definedHeight) <= slack)
                && string.Equals(
                    DxfReader.Decode(words, true),
                    DxfReader.Decode(_decode(_words), true),
                    StringComparison.Ordinal
                );
        }
    }
}
