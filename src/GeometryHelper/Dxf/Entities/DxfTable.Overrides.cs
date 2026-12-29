using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    // What a table holds of its own over its style, set: its title and header left out, its margins, and a cell's margins.
    public sealed partial class DxfTable
    {
        // Which of the title (1) and the header (2) were set shown while the table was in no drawing.
        private int _shownWhenAdded;

        // Refuses a title or header set shown before adding that the drawing cannot show: over a style that leaves it out, only
        // the TABLECONTENT of R2007 on does.
        private void CheckShownWhenAdded(DxfDatabase database)
        {
            if (_shownWhenAdded == 0 || database.File.Supports(1021))
            {
                return;
            }

            string current = database.Tablestyle;
            var style =
                (
                    database.TableStyleDictionary?.Contains(current) == true
                        ? database.TableStyleDictionary[current]
                        : null
                ) as DxfTableStyle
                ?? (
                    database.TableStyleDictionary?.Contains("Standard") == true
                        ? database.TableStyleDictionary["Standard"] as DxfTableStyle
                        : null
                );

            if (
                (_shownWhenAdded & 1) != 0 && style?.IsTitleSuppressed == true
                || (_shownWhenAdded & 2) != 0 && style?.IsHeaderSuppressed == true
            )
            {
                throw new InvalidOperationException(
                    "The table's title or header was set shown over a table style that leaves it out, which only a drawing of "
                        + "R2007 (AC1021) or later shows: set the style's instead."
                );
            }
        }

        private void ShowWhatWasSetShown()
        {
            int shown = _shownWhenAdded;
            _shownWhenAdded = 0;

            if ((shown & 1) != 0)
            {
                IsTitleSuppressed = false;
            }

            if ((shown & 2) != 0)
            {
                IsHeaderSuppressed = false;
            }
        }

        // The flags of a cell's TABLEFORMAT (91) for its margins, in the order CELLMARGIN lists them: top, left, bottom, right.
        private static readonly int[] MarginSideFlags = { 0x800, 0x400, 0x2000, 0x1000 };

        /// <summary>
        /// Leaves the title (280) or the header (281) out or shows it: the table's own flag where it differs from its style's,
        /// else none, and the rows of its TABLECONTENT, which AutoCAD 2021 reads it from, given the kinds of their places.
        /// </summary>
        private void SetSuppressed(int code, bool value)
        {
            // In no drawing a table has no style to show a title over: that it is to be shown is kept, and done once added.
            if (!IsResident)
            {
                int bit = 1 << (code - 280);
                _shownWhenAdded = value ? _shownWhenAdded & ~bit : _shownWhenAdded | bit;
            }

            if (value == LeftOut(code))
            {
                return;
            }

            CheckEditable();

            // Shown over a style that leaves it out, AutoCAD 2021 reads it from the rows of the TABLECONTENT alone: a table of
            // flags only was read without its title.
            bool overStyle = !value && StyleLeavesOut(code);

            if (overStyle && (!IsResident || !Item.File.Supports(1021)))
            {
                throw new InvalidOperationException(
                    "The table style leaves it out, and only the TABLECONTENT of a drawing of R2007 (AC1021) or later shows it "
                        + "over its style: set the style's instead."
                );
            }

            bool titleOn = code == 280 ? !value : !IsTitleSuppressed;
            bool headerOn = code == 281 ? !value : !IsHeaderSuppressed;
            KeepContent();
            bool listed = true;

            if (overStyle)
            {
                MergeAsLoaded();
                listed = ContentItem() == null || Listed();

                if (ContentItem() == null)
                {
                    NewContent();
                }
            }

            int rank = code - 280;
            DxfDimGroups g = ReadToWrite().Groups;

            if (value == StyleLeavesOut(code) && !(value && ShownOverStyle(code)))
            {
                DropOwn(g, code, rank);
            }
            else
            {
                SetOwn(g, code, rank, value ? "1" : "0");
            }

            g.Write(Order);
            int[] kinds = PlaceKinds(NumRows, titleOn, headerOn);
            EditContent(true, null, grid =>
            {
                for (int r = 0; r < grid.Rows.Count && r < kinds.Length; r++)
                {
                    ContentRow row = grid.Rows[r];
                    int at = row.Tail.FindIndex(t => t.Key == 1 && t.Value.Trim() == "TABLEROW_BEGIN");

                    // A row of a cell style a user made (an id above 3) keeps it.
                    if (
                        at < 0
                        || at + 1 >= row.Tail.Count
                        || row.Tail[at + 1].Key != 90
                        || WholeOf(row.Tail[at + 1].Value, 0) > 3
                    )
                    {
                        continue;
                    }

                    string style = (kinds[r] + 1).ToString(CultureInfo.InvariantCulture);

                    if (row.Tail[at + 1].Value.Trim() != style && row.Cells.Count > 0)
                    {
                        row.Tail[at + 1] = new KeyValuePair<int, string>(90, style);
                        row.Cells[0].Dirty = true;
                        grid.Changed = true;
                    }
                }
            });
            _cellMargins = null;

            if (!listed)
            {
                Recompose(StyleHandle());
            }
        }

        // Writes the table's own group of a code, its bit of 93 the rank's: where it has one after its last cell or in its head,
        // there; else in its head after its flags in the order of the ranks, as AutoCAD 2021 writes them.
        private void SetOwn(DxfDimGroups g, int code, int rank, string text)
        {
            var layout = new Layout(g);

            for (int i = g.List.Count - 1; layout.CellStart.Count > 0 && i >= layout.CellsEnd; i--)
            {
                if (g.List[i].Key == code)
                {
                    g.List[i] = new KeyValuePair<int, string>(code, text);
                    return;
                }
            }

            int headTo = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            var head = new DxfDimGroups.Range(g.Sub.From, headTo);
            bool had = g.Find(93, head) >= 0;
            g.Set(93, (g.Whole(93, head, 0) | (1 << rank)).ToString(CultureInfo.InvariantCulture), head, Order);
            headTo += had ? 0 : 1;
            int[] ranks = HeadRanks(g, headTo, out int from, out int to);

            for (int i = from; i < to; i++)
            {
                if (g.List[i].Key == code)
                {
                    g.List[i] = new KeyValuePair<int, string>(code, text);
                    return;
                }
            }

            int at = from;

            while (at < to && ranks[at - from] >= 0 && ranks[at - from] < rank)
            {
                at++;
            }

            g.Insert(at, new KeyValuePair<int, string>(code, text));
        }

        /// <summary>The table's own margin left and right (code 40) or above and below (41), and the one its TABLECONTENT holds for the table.</summary>
        private void SetTableMargin(int code, double value)
        {
            Guard.NonNegative(value, nameof(value), "A cell's margin has to be a finite number of nought or more.");

            if (Math.Abs(value - Margin(code)) <= 0.0)
            {
                return;
            }

            CheckEditable();
            KeepContent();
            DxfDimGroups g = ReadToWrite().Groups;
            SetOwn(g, code, code == 40 ? 3 : 4, AsReal(value));
            g.Write(Order);
            SetContentTableMargins(code == 40 ? 1 : 0, value);
            _cellMargins = null;
        }

        // AutoCAD reads a table's margins from the TABLECONTENT before its own groups: the table's format there is given them,
        // all four, as AutoCAD 2021 writes a table whose margins were set; side 0 above and below, 1 left and right.
        private void SetContentTableMargins(int side, double value)
        {
            DxfItem content = IsResident ? ContentItem() : null;

            if (content == null)
            {
                return;
            }

            List<DxfTypedValue> all = Item.File.TailOf(content, 0);
            var groups = new List<KeyValuePair<int, string>>(all.Count);

            foreach (DxfTypedValue group in all)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            int at = groups.FindIndex(t => t.Key == 100 && t.Value.Trim() == "AcDbFormattedTableData");
            at = at < 0 ? -1 : groups.FindIndex(at, t => t.Key == 1 && t.Value.Trim() == "TABLEFORMAT_BEGIN");
            double[] sides = new double[4];

            for (int k = 0; k < 4; k++)
            {
                sides[k] = k % 2 == side ? value : Margin(k % 2 == 0 ? 41 : 40);
            }

            if (at >= 0 && PutMargins(groups, at, sides, _ => true))
            {
                Item.File.ReplaceTail(content, at, groups.GetRange(at, groups.Count - at));
            }
        }

        // Writes margins into the format that begins at a place (1 TABLEFORMAT_BEGIN): its CELLMARGIN's sides asked for, their
        // flags set; a format that holds nothing, or no margins, is given them. False where it is in no form known.
        private static bool PutMargins(
            List<KeyValuePair<int, string>> groups,
            int at,
            double[] sides,
            Func<int, bool> asked
        )
        {
            int end = at < 0 ? -1 : groups.FindIndex(at, t => t.Key == 309 && t.Value.Trim() == "TABLEFORMAT_END");

            if (end < 0 || at + 2 >= end || groups[at + 2].Key != 170)
            {
                return false;
            }

            int flags = 0;

            for (int k = 0; k < 4; k++)
            {
                flags |= asked(k) ? MarginSideFlags[k] : 0;
            }

            KeyValuePair<int, string> G(int code, string text) => new KeyValuePair<int, string>(code, text);
            var section = new List<KeyValuePair<int, string>>
            {
                G(171, "1"),
                G(301, "MARGIN"),
                G(1, "CELLMARGIN_BEGIN"),
            };

            foreach (double margin in sides)
            {
                section.Add(G(40, AsReal(margin)));
            }

            string spacing = AsReal(0.18);
            section.Add(G(40, spacing));
            section.Add(G(40, spacing));
            section.Add(G(309, "CELLMARGIN_END"));

            if (WholeOf(groups[at + 2].Value, 0) == 0)
            {
                var format = new List<KeyValuePair<int, string>>
                {
                    G(170, "1"),
                    G(91, flags.ToString(CultureInfo.InvariantCulture)),
                    G(92, "0"),
                    G(62, "257"),
                    G(93, "1"),
                    G(300, "CONTENTFORMAT"),
                    G(1, "CONTENTFORMAT_BEGIN"),
                    G(90, "0"),
                    G(91, "0"),
                    G(92, "512"),
                    G(93, "0"),
                    G(300, ""),
                    G(40, "0.0"),
                    G(140, "1.0"),
                    G(94, "1"),
                    G(62, "0"),
                    G(340, "0"),
                    G(144, AsReal(0.18)),
                    G(309, "CONTENTFORMAT_END"),
                };
                format.AddRange(section);
                format.Add(G(94, "0"));
                groups.RemoveRange(at + 2, end - at - 2);
                groups.InsertRange(at + 2, format);
                return true;
            }

            int flagged = groups.FindIndex(at + 3, end - at - 3, t => t.Key == 91);

            if (flagged < 0)
            {
                return false;
            }

            groups[flagged] = G(91, (WholeOf(groups[flagged].Value, 0) | flags).ToString(CultureInfo.InvariantCulture));
            int margins = groups.FindIndex(at, end - at, t => t.Key == 1 && t.Value.Trim() == "CELLMARGIN_BEGIN");

            if (margins >= 0)
            {
                for (int k = 0; k < 4 && margins + 1 + k < end; k++)
                {
                    if (asked(k))
                    {
                        groups[margins + 1 + k] = G(40, AsReal(sides[k]));
                    }
                }

                return true;
            }

            // A format of a look or lines alone: its margins go after its content format, before its lines.
            int content = groups.FindIndex(at, end - at, t => t.Key == 309 && t.Value.Trim() == "CONTENTFORMAT_END");

            if (content < 0)
            {
                return false;
            }

            if (groups[content + 1].Key == 171)
            {
                groups.RemoveAt(content + 1);
            }

            groups.InsertRange(content + 1, section);
            return true;
        }

        /// <summary>
        /// Gets the margin of one side of a cell's content, as AutoCAD's <c>GetMargin</c>: the cell's own (its TABLECONTENT),
        /// else the table's own, else what its table style gives its kind of row. A cell given 2.5 on its left and 0.75 at its
        /// top reads 2.5 and 0.75, its right and bottom the table's.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="margin">The side, one of them.</param>
        /// <returns>The margin.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="ArgumentException">Thrown when not exactly one side is asked for.</exception>
        /// <remarks>
        /// <see cref="RecomputeTableBlock"/> draws the words as AutoCAD 2021 does, the left margin from both sides and the top
        /// margin from above and below: the right and bottom margins are kept and not drawn.
        /// </remarks>
        public double GetMargin(int row, int column, DxfCellMargins margin)
        {
            Read().CellOf(row, column);
            int side = SideOf(margin);
            CellMargins(row, column, out _, out _);
            // The cell's own, also of one a merged block covers, as AutoCAD 2021 reads it.
            return _cellMargins.Side(row * _cellMargins.Columns + column, side);
        }

        /// <summary>
        /// Gives a cell margins of its own, as AutoCAD's <c>SetMargin</c>: written into the cell's format in the table's
        /// TABLECONTENT, which a table of none is given first (<see cref="SetCellState"/>). The block AutoCAD drew the table
        /// with is not drawn anew.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="margins">The sides, one or more.</param>
        /// <param name="value">The margin, nought or more.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's, or the margin is not a finite number of nought or more.</exception>
        /// <exception cref="ArgumentException">Thrown when no side is given, or one AutoCAD has none of.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or not in a drawing, the drawing is one before R2007, or the TABLECONTENT has no such cell.</exception>
        public void SetMargin(int row, int column, DxfCellMargins margins, double value)
        {
            Read().CellOf(row, column);
            CheckSides(margins);
            Guard.NonNegative(value, nameof(value), "A cell's margin has to be a finite number of nought or more.");
            CheckEditable();

            if (!IsResident || !Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "The table holds no TABLECONTENT to keep a cell's margins in: it is not in a drawing, or the drawing is one before R2007 (AC1021)."
                );
            }

            var sides = new double[4];
            bool differs = false;

            for (int k = 0; k < 4; k++)
            {
                double now = GetMargin(row, column, (DxfCellMargins)(1 << k));
                sides[k] = (margins & (DxfCellMargins)(1 << k)) != 0 ? value : now;
                differs |= Math.Abs(sides[k] - now) > 0.0;
            }

            if (!differs)
            {
                return;
            }

            MergeAsLoaded();
            KeepContent();
            bool listed = ContentItem() == null || Listed();

            if (ContentItem() == null)
            {
                NewContent();
            }

            EditContent(true, null, grid =>
            {
                ContentGridCell cell =
                    row < grid.Rows.Count && column < grid.Rows[row].Cells.Count ? grid.Rows[row].Cells[column] : null;
                int at = cell?.Groups.FindIndex(t => t.Key == 300 && t.Value.Trim() == "CELLTABLEFORMAT") ?? -1;

                if (at < 0 || !PutMargins(cell.Groups, at + 1, sides, k => (margins & (DxfCellMargins)(1 << k)) != 0))
                {
                    throw new InvalidOperationException(
                        "The TABLECONTENT of the table " + Handle + " has no format of such a cell."
                    );
                }

                cell.Dirty = true;
                grid.Changed = true;
            });

            // Read anew: the margins kept were read before the write.
            _cellMargins = null;

            if (!listed)
            {
                Recompose(StyleHandle());
            }
        }

        private static void CheckSides(DxfCellMargins margins) =>
            Guard.Argument(
                margins != 0 && (margins & ~(DxfCellMargins)15) == 0,
                nameof(margins),
                "A side of a cell is top (1), left (2), bottom (4) or right (8)."
            );

        // The place of one side in CELLMARGIN: top, left, bottom, right.
        internal static int SideOf(DxfCellMargins margin)
        {
            for (int k = 0; k < 4; k++)
            {
                if (margin == (DxfCellMargins)(1 << k))
                {
                    return k;
                }
            }

            throw new ArgumentException(
                "One side of a cell is asked for: top (1), left (2), bottom (4) or right (8).",
                nameof(margin)
            );
        }
    }
}
