using System;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// The extents a DWG gives an MTEXT, its groups 42 and 43, which no DXF holds: kept beside the drawing read from it, by
    /// handle, and written into a DWG again while the words, their height and the MTEXT's widths are as they were.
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

        /// <summary>The height of the words, group 43.</summary>
        internal double ExtentsHeight { get; }

        /// <summary>The width of the words, group 42.</summary>
        internal double ExtentsWidth { get; }

        /// <summary>Whether an MTEXT of these words, height of letters, width and, where given, defined height is the one read.</summary>
        internal bool IsOf(string words, double textHeight, double width, double? definedHeight)
        {
            double slack = Tolerance.Default.EqualPoint;
            return Math.Abs(textHeight - _textHeight) <= slack
                && Math.Abs(width - _width) <= slack
                && (definedHeight == null || Math.Abs(definedHeight.Value - _definedHeight) <= slack)
                && string.Equals(
                    DxfReader.Decode(words, true),
                    DxfReader.Decode(_decode(_words), true),
                    StringComparison.Ordinal
                );
        }
    }
}
