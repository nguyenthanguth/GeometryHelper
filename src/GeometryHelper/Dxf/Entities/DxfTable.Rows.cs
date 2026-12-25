using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    // The rows a table grows to hold its cells, as AutoCAD 2021's table lays itself out when it is closed.
    public sealed partial class DxfTable
    {
        // What the content of a block of merged cells (a cell alone is a block of one) asks of the rows it spans, the margins
        // above and below in.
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

        /// <summary>
        /// Draws the table anew as <see cref="RecomputeTableBlock()"/> does with every row left as high as it is, however its
        /// cells fill it: the picture of a table a block copies, which must stand where the table does.
        /// </summary>
        internal void RecomputeTableBlockKeepingRows() => DrawPicture(null, false);

        // The height the words of a cell need, the margins left out: wrapped as the picture wraps them and turned in their
        // cell, the box they fill then, a word too long for the cell broken between its letters; zero where the drawing's
        // fonts do not measure them. A quarter turn wraps them in the cell's height, and asks nothing of the row.
        private static double WordsHeight(DxfMText mtext, double spin)
        {
            DxfRotationAngle quarters = Quarters(spin);

            if (quarters == DxfRotationAngle.Degrees090 || quarters == DxfRotationAngle.Degrees270)
            {
                return 0.0;
            }

            if (!mtext.TryLaidSize(out double wide, out double high))
            {
                return 0.0;
            }

            // Words wider than their room hold one too long for it, broken between its letters and measured again.
            if (wide > mtext.Width + Tolerance.Default.EqualPoint && Broken(mtext) is DxfMText broken)
            {
                broken.TryLaidSize(out wide, out high);
            }

            double sine = Math.Abs(Math.Sin(spin));

            // Turned by 30 degrees "alpha beta gamma" asks its height by the cosine and its width, 0.1 more as AutoCAD lays
            // it, by the sine.
            return high > 0.0 && sine > 1E-9 ? (wide + 0.1) * sine + high * Math.Abs(Math.Cos(spin)) : high;
        }

        // Raises each row that is lower than what its cells ask, as AutoCAD 2021 does, and tells whether one was raised: a
        // row never comes down. A block of one row raises it to what it needs; a block across rows, in the order of the asks,
        // raises the rows it spans in proportion to their heights until they hold it (a block of 12 lines over two rows of
        // 12 and 20 makes 32.67 and 54.45).
        private bool GrowRows(List<RowAsk> asks)
        {
            int rows = NumRows;
            var heights = new double[rows];

            for (int r = 0; r < rows; r++)
            {
                heights[r] = RowHeight(r);
            }

            var wanted = (double[])heights.Clone();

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

            for (int r = 0; r < rows; r++)
            {
                if (wanted[r] > heights[r] + Tolerance.Default.EqualPoint && !double.IsInfinity(wanted[r]))
                {
                    SetRowHeight(r, wanted[r]);
                    grown = true;
                }
            }

            return grown;
        }
    }
}
