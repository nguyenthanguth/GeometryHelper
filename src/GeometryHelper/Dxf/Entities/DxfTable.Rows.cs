using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    // The rows a table grows, and the columns it widens, to hold its cells, as AutoCAD 2021's table lays itself out when it is
    // closed.
    public sealed partial class DxfTable
    {
        // What the content of a block of merged cells (a cell alone is a block of one) asks of the rows it spans, the margins
        // above and below in; or of the columns, the margins left and right in (Top and Bottom its first and last column then).
        private struct RowAsk
        {
            internal RowAsk(int top, int bottom, double need)
            {
                Top = top;
                Bottom = bottom;
                Need = need;
            }

            internal int Top { get; }

            internal int Bottom { get; }

            internal double Need { get; }
        }

        // The words of each cell as they were last laid out for the rows, by row * columns + column, so that a redraw lays out
        // those alone that are new, or in another font, height, width, width factor or oblique angle: 4 000 cells laid out again
        // took 50 ms of a redraw.
        private Dictionary<
            int,
            ((DxfFont, DxfFonts.Big, string, double, double, double, double) Of, double Wide, double High)
        > _laidWords;

        /// <summary>
        /// Draws the table anew as <see cref="RecomputeTableBlock()"/> does with every row left as high as it is, however its
        /// cells fill it: the picture of a table a block copies, which must stand where the table does.
        /// </summary>
        internal void RecomputeTableBlockKeepingRows() => DrawPicture(null, false);

        // The height the words of a cell need, the margins left out, and the width their turned box needs: wrapped as the picture
        // wraps them (in the cell's width, or its height turned a quarter) and turned in their cell, the box they fill then, a
        // word too long for the cell broken between its letters; zeros where the drawing's fonts do not measure them. Words
        // turned a quarter ask nothing of the row, and those not turned nothing of the column.
        private (double High, double Across) WordsNeed(
            int cell,
            string words,
            DxfMText mtext,
            double spin,
            string styleName,
            Dictionary<string, (DxfFont Font, DxfFonts.Big Big)> fonts
        )
        {
            DxfRotationAngle quarters = Quarters(spin);
            bool quarter = quarters == DxfRotationAngle.Degrees090 || quarters == DxfRotationAngle.Degrees270;

            // The font of a text style is found once a drawing of the table, not once a cell.
            if (!fonts.TryGetValue(styleName, out (DxfFont Font, DxfFonts.Big Big) laying))
            {
                mtext.TryLayingFont(out laying.Font, out laying.Big, true);
                fonts.Add(styleName, laying);
            }

            if (laying.Font == null)
            {
                return (0.0, 0.0);
            }

            DxfTextStyleTableRecord style = mtext.LayingStyle();
            var of = (
                laying.Font,
                laying.Big,
                words,
                mtext.TextHeight,
                mtext.Width,
                style.XScale,
                style.ObliquingAngle
            );
            _laidWords = _laidWords
                ?? new Dictionary<
                    int,
                    ((DxfFont, DxfFonts.Big, string, double, double, double, double) Of, double Wide, double High)
                >();

            if (!_laidWords.TryGetValue(cell, out var laid) || !laid.Of.Equals(of))
            {
                if (!mtext.TryLaidSize(out double measured, out double tall, true))
                {
                    return (0.0, 0.0);
                }

                _laidWords[cell] = laid = (of, measured, tall);
            }

            double wide = laid.Wide;
            double high = laid.High;

            if (!(high > 0.0))
            {
                return (0.0, 0.0);
            }

            double sine = Math.Abs(Math.Sin(spin));
            double cosine = Math.Abs(Math.Cos(spin));

            if (!(sine > 1E-9))
            {
                return (high, 0.0);
            }

            // Turned by 30 degrees "alpha beta gamma" asks its height by the cosine and its width, 0.1 more as AutoCAD lays
            // it, by the sine; and its column the width by the cosine and the height by the sine.
            return quarter ? (0.0, high) : ((wide + 0.1) * sine + high * cosine, (wide + 0.1) * cosine + high * sine);
        }

        // Raises each row that is lower than what its cells ask, as AutoCAD 2021 does, or widens each column that is narrower
        // than what its turned words ask, and tells whether one was: neither ever comes down. A block of one row raises it to
        // what it needs; a block across rows, in the order of the asks, raises the rows it spans in proportion to their heights
        // until they hold it (a block of 12 lines over two rows of 12 and 20 makes 32.67 and 54.45), and columns the same.
        private bool Grow(List<RowAsk> asks, bool columns)
        {
            int count = columns ? NumColumns : NumRows;
            var sizes = new double[count];

            for (int r = 0; r < count; r++)
            {
                sizes[r] = columns ? ColumnWidth(r) : RowHeight(r);
            }

            var wanted = (double[])sizes.Clone();

            foreach (RowAsk ask in asks)
            {
                if (ask.Top == ask.Bottom)
                {
                    wanted[ask.Top] = Math.Max(wanted[ask.Top], ask.Need);
                }
            }

            foreach (RowAsk ask in asks)
            {
                if (ask.Top == ask.Bottom)
                {
                    continue;
                }

                double spanned = 0.0;

                for (int r = ask.Top; r <= ask.Bottom; r++)
                {
                    spanned += wanted[r];
                }

                if (ask.Need > spanned + Tolerance.Default.EqualPoint)
                {
                    for (int r = ask.Top; r <= ask.Bottom; r++)
                    {
                        wanted[r] =
                            spanned > 0.0 ? wanted[r] * (ask.Need / spanned) : ask.Need / (ask.Bottom - ask.Top + 1);
                    }
                }
            }

            bool grown = false;

            for (int r = 0; r < count; r++)
            {
                if (wanted[r] > sizes[r] + Tolerance.Default.EqualPoint && !double.IsInfinity(wanted[r]))
                {
                    if (columns)
                    {
                        SetColumnWidth(r, wanted[r]);
                    }
                    else
                    {
                        SetRowHeight(r, wanted[r]);
                    }

                    grown = true;
                }
            }

            return grown;
        }
    }
}
