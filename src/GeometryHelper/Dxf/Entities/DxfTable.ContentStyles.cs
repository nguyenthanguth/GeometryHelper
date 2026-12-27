using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // The text style the TABLECONTENT names for a cell, kept the one the cell has.
    public sealed partial class DxfTable
    {
        // AutoCAD 2021 takes a cell's text style from the table's record, and its TABLECONTENT names it too (340 of a
        // CONTENTFORMAT): one left naming the style before keeps that style in use, against a purge of it.
        private void SyncContentTextStyles(DxfCellRange range, string name)
        {
            if (!IsResident || Item.File.Database == null || ContentItem() == null)
            {
                return;
            }

            // The style given, or none: not read of the table, whose cells written one by one are then left apart.
            string wanted = name == null ? "0" : TextStyleHandle(name);

            EditContent(true, null, grid =>
            {
                for (int r = range.TopRow; r <= range.BottomRow && r < grid.Rows.Count; r++)
                {
                    for (int c = range.LeftColumn; c <= range.RightColumn && c < grid.Rows[r].Cells.Count; c++)
                    {
                        ContentGridCell cell = grid.Rows[r].Cells[c];

                        if (NameTextStyle(cell.Groups, wanted))
                        {
                            cell.Dirty = true;
                            grid.Changed = true;
                        }
                    }
                }
            });
        }

        // Writes the style in the place of each a cell's CONTENTFORMATs name: one that names none (0) is left, AutoCAD 2021
        // reading the record's. The flag of a content's own style goes with the style.
        private static bool NameTextStyle(List<KeyValuePair<int, string>> groups, string wanted)
        {
            bool changed = false;
            int flags = -1;

            void Give(int at, string value)
            {
                groups[at] = new KeyValuePair<int, string>(groups[at].Key, value);
                changed = true;
            }

            for (int i = 0; i < groups.Count; i++)
            {
                string value = groups[i].Value.Trim();

                if (groups[i].Key == 1 && value == "CONTENTFORMAT_BEGIN")
                {
                    flags = i + 1;
                }
                else if (
                    flags >= 0
                    && groups[i].Key == 340
                    && value != "0"
                    && !string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase)
                )
                {
                    Give(i, wanted);

                    if (
                        wanted == "0"
                        && flags >= 0
                        && flags < groups.Count
                        && groups[flags].Key == 90
                        && int.TryParse(groups[flags].Value.Trim(), out int mask)
                    )
                    {
                        Give(flags, (mask & ~ContentTextStyle).ToString(CultureInfo.InvariantCulture));
                    }
                }
                else if (groups[i].Key == 309 && value == "CONTENTFORMAT_END")
                {
                    flags = -1;
                }
            }

            return changed;
        }
    }
}
