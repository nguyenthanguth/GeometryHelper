using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // The records of a broken table: its pieces' rows put into it as the drawing is opened, and taken out into tables of
    // their own as it is saved.
    public sealed partial class DxfTable
    {
        /// <summary>The place after the last cell of a table's groups, the one whose first group (171) is at a place.</summary>
        internal static int EndOfCells(List<KeyValuePair<int, string>> groups, int lastCell) =>
            Layout.EndOfLast(groups, lastCell, groups.Count);

        /// <summary>The table's record in its file, for the joining and splitting of its pieces.</summary>
        internal DxfItem Record => Item;

        /// <summary>
        /// Gives the table the rows of its later pieces, each piece's labels repeated from the first left out, and erases the
        /// pieces; nothing where their rows are not those the breaks say.
        /// </summary>
        internal void Join(IReadOnlyList<DxfTable> pieces, TableBreaks breaks)
        {
            Layout main = Read();
            int columns = main.Columns;
            var heights = new List<KeyValuePair<int, string>>();
            var cells = new List<KeyValuePair<int, string>>();
            int rows = main.Rows;

            // The rows before a piece's first are the labels it repeats, which the first piece holds too.
            if (rows != breaks.Pieces[0].Last + 1 || main.RowAt.Count != rows || main.CellStart.Count != rows * columns)
            {
                return;
            }

            for (int k = 0; k < pieces.Count; k++)
            {
                Layout piece = pieces[k].Read();
                int body = breaks.Pieces[k + 1].Last - breaks.Pieces[k + 1].First + 1;
                int labels = piece.Rows - body;

                if (
                    piece.Columns != columns
                    || body < 1
                    || labels < 0
                    || piece.RowAt.Count != piece.Rows
                    || piece.CellStart.Count != piece.Rows * columns
                )
                {
                    return;
                }

                heights.AddRange(piece.RowAt.Skip(labels).Select(at => piece.Groups.List[at]));
                int from = piece.CellStart[labels * columns];
                cells.AddRange(piece.Groups.List.GetRange(from, piece.CellsEnd - from));
                rows += body;
            }

            DxfFile file = Item.File;
            var was = new DxfFile.JoinedTable { Written = file.RecordAt(Item, 0) };
            was.Handles.AddRange(pieces.Select(piece => piece.Handle));
            was.Blocks.AddRange(
                pieces.Where(piece => piece.BlockTableRecord != null).Select(piece => piece.BlockTableRecord.Handle)
            );
            DxfItem style = file.ObjectItem(Own().Text(342, Own().Sub));

            if (style != null)
            {
                was.Style = style.Handle;
                was.WrittenStyle = file.RecordAt(style, 0);
            }

            var items = pieces.Select(piece => piece.Item).ToList();

            foreach (DxfTable piece in pieces.OrderBy(piece => piece.Item.First))
            {
                was.Pieces.Add(
                    new KeyValuePair<ulong, DxfFile.Rec>(
                        file.HandleBefore(piece.Item, items),
                        file.RecordAt(piece.Item, 0)
                    )
                );
            }

            // A piece that does not stand where the breaks put it was put there: AutoCAD 2021 keeps it, by a manual position.
            var offsets = pieces.Select(piece => piece.Position - Position).ToList();
            bool placed = false;

            for (int k = 0; k < offsets.Count; k++)
            {
                if ((offsets[k] - breaks.Pieces[k + 1].Offset).Length > Tolerance.Default.EqualPoint)
                {
                    PlaceEntry(breaks, k + 1, offsets[k]);
                    breaks.Options |= BreaksManualPositions;
                    placed = true;
                }
            }

            DxfDimGroups g = Own();
            g.List.InsertRange(main.CellsEnd, cells);
            g.List.InsertRange(main.RowAt[main.RowAt.Count - 1] + 1, heights);
            g.Set(91, rows.ToString(CultureInfo.InvariantCulture), Head(g), Order);
            g.Write(Order);

            foreach (DxfTable piece in pieces)
            {
                piece.Erase();
            }

            if (placed)
            {
                WriteBreaks(breaks);
            }

            was.Joined = file.RecordAt(Item, 0);
            was.Breaks = BreakRecord().Data.ToList();

            if (file.JoinedTables == null)
            {
                file.JoinedTables = new Dictionary<string, DxfFile.JoinedTable>(StringComparer.OrdinalIgnoreCase);
            }

            file.JoinedTables[Handle] = was;
        }

        /// <summary>Whether the table and its breaks stand as joining left them, and the pieces' blocks are there.</summary>
        internal bool IsAsJoined(DxfFile.JoinedTable joined)
        {
            DxfFile.Rec now = Item.File.RecordAt(Item, 0);
            DxfXrecord record = BreakRecord();
            int length = joined.Joined.End - joined.Joined.Start;

            DxfDatabase database = Item.File.Database;

            if (
                record == null
                || now.End - now.Start != length
                || !joined.Blocks.All(block => database.TryGetObject(block, out DxfDBObject found) && !found.IsErased)
            )
            {
                return false;
            }

            for (int i = 0; i < length; i++)
            {
                if (now.Bytes[now.Start + i] != joined.Joined.Bytes[joined.Joined.Start + i])
                {
                    return false;
                }
            }

            IReadOnlyList<DxfTypedValue> data = record.Data;
            return data.Count == joined.Breaks.Count
                && !data.Where(
                        (group, i) =>
                            group.TypeCode != joined.Breaks[i].TypeCode
                            || !string.Equals(group.Value, joined.Breaks[i].Value, StringComparison.Ordinal)
                    )
                    .Any();
        }

        /// <summary>
        /// Splits the table into its pieces, as AutoCAD 2021 writes a broken table: its block drawn with every piece, its
        /// record left the rows of the first, each later piece a table of its own beside it, named by the breaks.
        /// </summary>
        internal void Split()
        {
            TableBreaks breaks = ReadBreaks();

            if (breaks == null || breaks.Kind != 1)
            {
                return;
            }

            breaks.TopRows = (breaks.Options & BreaksRepeatTop) != 0 ? LabelRows() : 0;
            List<BreakPiece> pieces = LayOut(breaks);
            breaks.Pieces.Clear();
            breaks.Pieces.AddRange(pieces);
            breaks.Handles.Clear();

            if (pieces.Count > 1)
            {
                RecomputeTableBlockKeepingRows();
                Layout layout = Read();
                var owner = (DxfBlockTableRecord)Owner;
                GeoPoint3 position = Position;

                for (int k = 1; k < pieces.Count; k++)
                {
                    int labels = Math.Min(breaks.TopRows, pieces[k].First);
                    List<int> rows = Enumerable
                        .Range(0, labels)
                        .Concat(Enumerable.Range(pieces[k].First, pieces[k].Last - pieces[k].First + 1))
                        .ToList();
                    var piece = new DxfTable(position + pieces[k].Offset, 1, 1, 1.0, 1.0);
                    owner.AppendEntity(piece);
                    piece.TakeRows(this, layout, rows, labels == 0, position + pieces[k].Offset);
                    breaks.Handles.Add(piece.Handle);
                }

                TakeRows(this, layout, Enumerable.Range(0, pieces[0].Last + 1).ToList(), false, position);
            }

            WriteBreaks(breaks, false);
        }

        // Gives the table some rows of another, itself included, with that table's head, widths and looks, and draws it. A
        // piece of rows of data alone leaves out the title and the header, as AutoCAD 2021 writes it (93 3, 280 1, 281 1).
        private void TakeRows(DxfTable source, Layout layout, List<int> rows, bool data, GeoPoint3 point)
        {
            int columns = layout.Columns;
            List<KeyValuePair<int, string>> all = layout.Groups.List;
            int firstRow = layout.RowAt[0];
            int afterRows = layout.RowAt[layout.RowAt.Count - 1] + 1;
            int firstCell = layout.CellStart[0];
            DxfDimGroups g = Own();
            string block = g.Text(2, g.Base);
            string record = g.Text(343, g.Sub);

            var made = new List<KeyValuePair<int, string>>(all.GetRange(0, firstRow));
            made.AddRange(rows.Select(r => all[layout.RowAt[r]]));
            made.AddRange(all.GetRange(afterRows, firstCell - afterRows));

            foreach (int r in rows)
            {
                int from = layout.CellStart[r * columns];
                int to =
                    (r + 1) * columns < layout.CellStart.Count ? layout.CellStart[(r + 1) * columns] : layout.CellsEnd;
                made.AddRange(all.GetRange(from, to - from));
            }

            made.AddRange(all.GetRange(layout.CellsEnd, all.Count - layout.CellsEnd));

            // The second subclass marker stands where the source's does, before the heights.
            g.ReplaceAll(made);
            g.Set(2, block, g.Base, Order);
            g.SetPoint(10, WorldToOcs(source.Normal, point), g.Base, Order, Origin);

            if (record != null)
            {
                g.Set(343, record, Head(g), Order);
            }

            g.Set(91, rows.Count.ToString(CultureInfo.InvariantCulture), Head(g), Order);

            if (data)
            {
                int flags = g.Whole(93, Head(g), 0) | 3;
                g.Set(93, flags.ToString(CultureInfo.InvariantCulture), Head(g), Order);

                // Both after 96 and before the heights, where the order of the head has no place for them.
                foreach (int code in new[] { 280, 281 })
                {
                    int flag = g.List.FindIndex(entry => entry.Key == 96) + 1;
                    int height = g.List.FindIndex(flag, entry => entry.Key == 141);
                    int at = g.List.FindIndex(flag, height - flag, entry => entry.Key == code);

                    if (at >= 0)
                    {
                        g.List[at] = new KeyValuePair<int, string>(code, "1");
                    }
                    else
                    {
                        g.Insert(height, new KeyValuePair<int, string>(code, "1"));
                    }
                }
            }

            g.Write(Order);

            if (!ReferenceEquals(source, this))
            {
                Layer = source.Layer;
                Color = source.Color;
                Linetype = source.Linetype;
                LineWeight = source.LineWeight;
                RecomputeTableBlockKeepingRows();
            }
        }
    }
}
