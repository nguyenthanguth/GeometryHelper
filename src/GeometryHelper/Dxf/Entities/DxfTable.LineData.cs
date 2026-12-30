using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // A row's and a column's own cell style and custom data, which AutoCAD 2021 keeps in the TABLECONTENT alone: the style
    // the 90 after the row's TABLEROW_BEGIN or the column's TABLECOLUMN_BEGIN, the data the DATAMAP after the row's cells or
    // of the column, its items as a cell's (DxfTable.CustomData.cs).
    public sealed partial class DxfTable
    {
        /// <summary>
        /// Gets the id of the cell style of a row, as AutoCAD's <c>Rows[row].Style</c> names it: 1 Title, 2 Header, 3 Data,
        /// 101 on those a user made, the ids of <see cref="DxfTableStyle.GetCellStyleId"/>; 0 where the table has no
        /// TABLECONTENT to name one. A cell that names none of its own (<see cref="GetCellStyleId"/> 0) takes it.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <returns>The id; 0 for none.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        public int GetRowCellStyleId(int row)
        {
            CheckIndex(row, NumRows, nameof(row), "row");
            return StyleIdOf(RowGroups(ContentToRead(), row), "TABLEROW_BEGIN");
        }

        /// <summary>
        /// Gives a row a cell style, as AutoCAD's <c>Rows[row].Style</c> set: the id written into the row's TABLEROW_BEGIN. What
        /// kind of row it is (<see cref="RowType"/>) does not change.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="id">The id of a cell style of the table's style.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or not in a drawing, the drawing is one
        /// before R2007, or the TABLECONTENT has no such row.</exception>
        public void SetRowCellStyleId(int row, int id)
        {
            if (GetRowCellStyleId(row) != id)
            {
                SetLineStyle(true, row, id);
            }
        }

        /// <summary>
        /// Gets the id of the cell style of a column, as AutoCAD's <c>Columns[column].Style</c> names it; 0 where the column
        /// names none. The ids are those of <see cref="GetRowCellStyleId"/>.
        /// </summary>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The id; 0 for none.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's.</exception>
        public int GetColumnCellStyleId(int column)
        {
            CheckIndex(column, NumColumns, nameof(column), "column");
            return StyleIdOf(ColumnGroupsOf(ContentToRead(), column), "TABLECOLUMN_BEGIN");
        }

        /// <summary>Gives a column a cell style, as AutoCAD's <c>Columns[column].Style</c> set; 0 for none.</summary>
        /// <param name="column">The column, from nought.</param>
        /// <param name="id">The id of a cell style of the table's style; 0 for none.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or not in a drawing, the drawing is one
        /// before R2007, or the TABLECONTENT has no such column.</exception>
        public void SetColumnCellStyleId(int column, int id)
        {
            if (GetColumnCellStyleId(column) != id)
            {
                SetLineStyle(false, column, id);
            }
        }

        /// <summary>
        /// Gets an item of a row's own custom data by its key, as AutoCAD's <c>Rows[row].GetCustomData(key)</c>: an
        /// <see cref="int"/>, a <see cref="double"/> or a <see cref="string"/>. It is not the data of any of its cells.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="key">The key, told apart by its case.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the key is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the row has no item of the key.</exception>
        public object GetRowCustomData(int row, string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            CheckIndex(row, NumRows, nameof(row), "row");
            return TryGetItem(RowGroups(ContentToRead(), row), key, out object held)
                ? held
                : throw NoItem("The row " + row.ToString(CultureInfo.InvariantCulture), key);
        }

        /// <summary>
        /// Sets an item of a row's own custom data, as AutoCAD's <c>Rows[row].SetCustomData(key, value)</c>, as
        /// <see cref="SetCustomData(int, int, string, object)"/> sets one of a cell.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="key">The key: one line, not empty, and none of AutoCAD's own, which start <c>ACAD_ROUNDTRIP</c>.</param>
        /// <param name="value">The value: an <see cref="int"/>, a finite <see cref="double"/> or a <see cref="string"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when the key or the value is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the key or the value is not such.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the row is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or in no drawing, or is of a drawing
        /// before R2007 (AC1021), which keeps no custom data.</exception>
        public void SetRowCustomData(int row, string key, object value)
        {
            CheckIndex(row, NumRows, nameof(row), "row");
            SetLineData(true, row, key, value);
        }

        /// <summary>
        /// Gets an item of a column's own custom data by its key, as AutoCAD's <c>Columns[column].GetCustomData(key)</c>, as
        /// <see cref="GetRowCustomData"/> gets one of a row.
        /// </summary>
        /// <param name="column">The column, from nought.</param>
        /// <param name="key">The key, told apart by its case.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the key is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the column has no item of the key.</exception>
        public object GetColumnCustomData(int column, string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            CheckIndex(column, NumColumns, nameof(column), "column");
            return TryGetItem(ColumnGroupsOf(ContentToRead(), column), key, out object held)
                ? held
                : throw NoItem("The column " + column.ToString(CultureInfo.InvariantCulture), key);
        }

        /// <summary>
        /// Sets an item of a column's own custom data, as AutoCAD's <c>Columns[column].SetCustomData(key, value)</c>, as
        /// <see cref="SetRowCustomData"/> sets one of a row.
        /// </summary>
        /// <param name="column">The column, from nought.</param>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        /// <exception cref="ArgumentNullException">Thrown when the key or the value is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the key or the value is not one custom data takes.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the column is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased or in no drawing, or is of a drawing
        /// before R2007 (AC1021), which keeps no custom data.</exception>
        public void SetColumnCustomData(int column, string key, object value)
        {
            CheckIndex(column, NumColumns, nameof(column), "column");
            SetLineData(false, column, key, value);
        }

        private static List<KeyValuePair<int, string>> RowGroups(ContentGrid grid, int row) =>
            grid != null && row < grid.Rows.Count ? grid.Rows[row].Tail : null;

        private static List<KeyValuePair<int, string>> ColumnGroupsOf(ContentGrid grid, int column) =>
            grid != null && column < grid.Columns.Count ? grid.Columns[column] : null;

        // The place of the style (the 90 after TABLEROW_BEGIN or TABLECOLUMN_BEGIN); -1 where there is none.
        private static int LineStyleAt(List<KeyValuePair<int, string>> groups, string begins)
        {
            int begin = groups.FindIndex(g => g.Key == 1 && g.Value.Trim() == begins);
            return begin >= 0 && begin + 1 < groups.Count && groups[begin + 1].Key == 90 ? begin + 1 : -1;
        }

        private static int StyleIdOf(List<KeyValuePair<int, string>> groups, string begins)
        {
            int at = groups == null ? -1 : LineStyleAt(groups, begins);
            return at < 0 ? 0 : WholeOf(groups[at].Value, 0);
        }

        private void SetLineStyle(bool rowsOf, int line, int id)
        {
            CheckEditable();

            if (!IsResident || !Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "The table holds no TABLECONTENT to keep the cell style of a row or column in: it is not in a drawing, or the drawing is one before R2007 (AC1021)."
                );
            }

            MergeAsLoaded();
            KeepContent();
            bool listed = ContentItem() == null || Listed();

            EditLine(rowsOf, line, groups =>
            {
                int at = LineStyleAt(groups, rowsOf ? "TABLEROW_BEGIN" : "TABLECOLUMN_BEGIN");

                if (at < 0)
                {
                    return false;
                }

                groups[at] = new KeyValuePair<int, string>(90, id.ToString(CultureInfo.InvariantCulture));
                return true;
            });

            if (!listed)
            {
                Recompose(StyleHandle());
            }
        }

        private void SetLineData(bool rowsOf, int line, string key, object value)
        {
            List<KeyValuePair<int, string>> item = ItemOf(key, value);

            if (!IsResident)
            {
                throw new InvalidOperationException(
                    "Custom data is kept beside the table in its drawing: add the table to one first."
                );
            }

            CheckEditable();

            if (!Item.File.Supports(1021))
            {
                throw new InvalidOperationException(
                    "A drawing before R2007 (AC1021) keeps no custom data of a table's row or column."
                );
            }

            EditLine(rowsOf, line, groups =>
            {
                if (MapAt(groups, out _) < 0)
                {
                    return false;
                }

                PutItem(groups, key, item);
                return true;
            });
        }

        // Changes the groups of a row (after its cells) or a column of the TABLECONTENT, which a table with none is given
        // first; where they are not as AutoCAD writes them, refuses.
        private void EditLine(bool rowsOf, int line, Func<List<KeyValuePair<int, string>>, bool> change)
        {
            if (ContentItem() == null)
            {
                NewContent();
            }

            bool done = false;
            EditContent(false, null, grid =>
            {
                List<KeyValuePair<int, string>> groups = rowsOf ? RowGroups(grid, line) : ColumnGroupsOf(grid, line);

                if (groups == null || !change(groups))
                {
                    return;
                }

                done = true;
                grid.Changed = true;

                // Written anew, not copied from the bytes read.
                if (rowsOf)
                {
                    grid.Rows[line].Start = -1;
                }
                else
                {
                    grid.HeadStartByte = -1;
                }
            });

            if (!done)
            {
                throw new InvalidOperationException(
                    "The TABLECONTENT of the table "
                        + Handle
                        + " does not hold its rows and columns as AutoCAD writes them, and is left as it is."
                );
            }
        }
    }
}
