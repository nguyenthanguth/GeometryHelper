using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfTableStyle
    {
        // The lines of a cell style in the order AutoCAD 2021 writes them, each by the number its cells give it (95).
        private static readonly DxfGridLineType[] MapLines =
        {
            DxfGridLineType.HorizontalTop,
            DxfGridLineType.HorizontalInside,
            DxfGridLineType.HorizontalBottom,
            DxfGridLineType.VerticalLeft,
            DxfGridLineType.VerticalInside,
            DxfGridLineType.VerticalRight,
        };

        /// <summary>The name of the entry of a style's extension dictionary that holds its map of cell styles.</summary>
        internal const string CellStyleMapName = "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP";

        /// <summary>
        /// Whether the style is one AutoCAD 2021 gives a map of its cell styles when it reads it: a style of a drawing of R2007
        /// or later that has no extension dictionary yet.
        /// </summary>
        internal bool NeedsCellStyleMap =>
            Item != null && IsResident && !IsErased && Item.File.Supports(1021) && CellStyleMapItem() == null;

        /// <summary>
        /// Gives the style the round trip AutoCAD 2021 makes of it when it reads the file (and which it reads the cell styles back
        /// from): an extension dictionary holding <c>ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP</c>, a CELLSTYLEMAP of the
        /// title, the header and the data, each its table format (fill, margins, the six lines) and its content format (text
        /// height, alignment, colour, text style), the names <c>_TITLE</c>, <c>_HEADER</c> and <c>_DATA</c> after them. A style
        /// the library holds is listed in the drawing's ACDB_RECOMPOSE_DATA, and the class CELLSTYLEMAP made.
        /// </summary>
        /// <returns>Whether it was made: false where the style needs none.</returns>
        internal bool MakeCellStyleMap()
        {
            if (!NeedsCellStyleMap)
            {
                return false;
            }

            DxfFile file = Item.File;
            List<KeyValuePair<int, string>> groups = CellStyleMapGroups();
            if (ExtensionDictionary == null)
            {
                DxfTable.MakeExtensionDictionary(file, Item, true);
            }
            ExtensionDictionary.Add(CellStyleMapName, "CELLSTYLEMAP", b =>
            {
                b.Group(100, "AcDbCellStyleMap");

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }
            });
            file.AddClass("CELLSTYLEMAP", "AcDbCellStyleMap", 1152);
            file.CountClassBy("CELLSTYLEMAP", 1);
            DxfTable.ListForRecompose(file, Handle, null);
            return true;
        }

        private static KeyValuePair<int, string> G(int code, string value) =>
            new KeyValuePair<int, string>(code, value);

        private static KeyValuePair<int, string> G(int code, int value) =>
            new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// The groups of the CELLSTYLEMAP after its subclass marker, as AutoCAD 2021 writes them for a style: the count of cell
        /// styles (3), then for the title, the header and the data its table format and its name.
        /// </summary>
        private List<KeyValuePair<int, string>> CellStyleMapGroups()
        {
            var groups = new List<KeyValuePair<int, string>> { G(90, 3) };
            DxfRowType[] kinds = { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };
            string[] names = { "_TITLE", "_HEADER", "_DATA" };

            for (int k = 0; k < 3; k++)
            {
                AddCellStyle(groups, kinds[k]);
                groups.Add(G(1, "CELLSTYLE_BEGIN"));
                groups.Add(G(90, k + 1));
                groups.Add(G(91, k == 2 ? 2 : 1));
                groups.Add(G(300, names[k]));
                groups.Add(G(309, "CELLSTYLE_END"));
            }

            return groups;
        }

        private void AddCellStyle(List<KeyValuePair<int, string>> groups, DxfRowType kind)
        {
            Model model = Peek();
            int cell = Kind(kind, nameof(kind));
            string margin = DxfTable.AsReal(Math.Abs(VerticalCellMargin));
            string side = DxfTable.AsReal(Math.Abs(HorizontalCellMargin));
            string textHandle = TextStyleHandle(kind);

            groups.Add(G(300, "CELLSTYLE"));
            groups.Add(G(1, "TABLEFORMAT_BEGIN"));
            groups.Add(G(90, 5));
            groups.Add(G(170, 1));
            groups.Add(G(91, 0));
            groups.Add(G(92, kind == DxfRowType.TitleRow ? 32768 : 0));
            groups.Add(G(62, IsBackgroundColorNone(kind) ? 257 : BackgroundColor(kind).ColorIndex));
            groups.AddRange(MapColour(IsBackgroundColorNone(kind) ? null : BackgroundColor(kind)));
            groups.Add(G(93, 1));
            groups.Add(G(300, "CONTENTFORMAT"));
            groups.Add(G(1, "CONTENTFORMAT_BEGIN"));
            groups.Add(G(90, 0));
            // The kind of value (92) and its unit (93), as AutoCAD 2021 writes those SetDataType gives.
            groups.Add(G(91, 0));
            groups.Add(G(92, Whole(model.Cell(cell, 90), 512)));
            groups.Add(G(93, Whole(model.Cell(cell, 91), 0)));
            groups.Add(G(300, model.Cell(cell, 1) ?? string.Empty));
            groups.Add(G(40, "0.0"));
            groups.Add(G(140, "1.0"));
            groups.Add(G(94, (int)Alignment(kind)));
            groups.Add(G(62, Color(kind).ColorIndex));
            groups.AddRange(MapColour(Color(kind)));
            groups.Add(G(340, textHandle));
            groups.Add(G(144, DxfTable.AsReal(TextHeight(kind))));
            groups.Add(G(309, "CONTENTFORMAT_END"));
            groups.Add(G(171, 1));
            groups.Add(G(301, "MARGIN"));
            groups.Add(G(1, "CELLMARGIN_BEGIN"));
            groups.Add(G(40, margin));
            groups.Add(G(40, side));
            groups.Add(G(40, margin));
            groups.Add(G(40, side));
            groups.Add(G(40, "0.18"));
            groups.Add(G(40, "0.18"));
            groups.Add(G(309, "CELLMARGIN_END"));
            groups.Add(G(94, MapLines.Length));

            foreach (DxfGridLineType line in MapLines)
            {
                groups.AddRange(GridFormat(line, kind));
            }

            groups.Add(G(309, "TABLEFORMAT_END"));
        }

        /// <summary>The handle of the text style of a kind of row; "0" where the drawing has none of its name.</summary>
        private string TextStyleHandle(DxfRowType kind)
        {
            string name = TextStyleName(kind);
            DxfTextStyleTable styles = Item.File.Database.TextStyleTable;
            return !string.IsNullOrEmpty(name) && styles.Has(name) ? styles[name].Handle ?? "0" : "0";
        }

        /// <summary>
        /// Changes, where the style has a map of its cell styles, those of the title, the header and the data (ids 1 to 3)
        /// whose kinds of row are among those given, by the model's index, and writes the map where anything changed.
        /// </summary>
        private void ChangeMap(int[] kinds, Action<List<KeyValuePair<int, string>>, DxfRowType> change)
        {
            DxfItem map = CellStyleMapItem();

            if (map == null)
            {
                return;
            }

            DxfRowType[] rows = { DxfRowType.TitleRow, DxfRowType.HeaderRow, DxfRowType.DataRow };
            List<DxfTypedValue> read = Item.File.TailOf(map, 0);
            List<MapEntry> entries = Entries(read, out int first);
            var groups = new List<KeyValuePair<int, string>>(read.Count);

            foreach (DxfTypedValue group in read)
            {
                groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
            }

            bool changed = false;

            // From the last entry on, so that the places of those before stay.
            for (int k = entries.Count - 1; k >= 0; k--)
            {
                MapEntry one = entries[k];

                if (
                    one.To <= one.From
                    || one.Id < 1
                    || one.Id > 3
                    || Array.IndexOf(kinds, Kind(rows[one.Id - 1], nameof(kinds))) < 0
                )
                {
                    continue;
                }

                List<KeyValuePair<int, string>> was = groups.GetRange(one.From, one.To - one.From + 1);
                var entry = new List<KeyValuePair<int, string>>(was);
                change(entry, rows[one.Id - 1]);

                if (entry.Count == was.Count && Same(entry, was))
                {
                    continue;
                }

                groups.RemoveRange(one.From, was.Count);
                groups.InsertRange(one.From, entry);
                changed = true;
            }

            if (changed)
            {
                Item.File.ReplaceTail(map, first, groups.GetRange(first, groups.Count - first));
            }
        }

        private static bool Same(List<KeyValuePair<int, string>> a, List<KeyValuePair<int, string>> b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Key != b[i].Key || a[i].Value != b[i].Value)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The groups a map puts after a colour's index (62) for a true one: 420, and 430 for one of a book.</summary>
        private static IEnumerable<KeyValuePair<int, string>> MapColour(DxfColor color)
        {
            if (color == null || !color.IsByColor)
            {
                yield break;
            }

            yield return G(420, color.ColorValue);

            if (!string.IsNullOrEmpty(color.ColorName))
            {
                yield return G(430, color.ColorName);
            }
        }

        /// <summary>Puts a colour in the place of the one whose index (62) stands at a place of a cell style of the map.</summary>
        private static void PutColour(List<KeyValuePair<int, string>> entry, int at, int index, DxfColor color)
        {
            entry[at] = G(62, index);

            while (at + 1 < entry.Count && (entry[at + 1].Key == 420 || entry[at + 1].Key == 430))
            {
                entry.RemoveAt(at + 1);
            }

            entry.InsertRange(at + 1, MapColour(color));
        }

        /// <summary>The GRIDFORMAT of a line of a kind of row, after its number (95), as the style's record gives its looks.</summary>
        private IEnumerable<KeyValuePair<int, string>> GridFormat(DxfGridLineType line, DxfRowType kind)
        {
            DxfColor color = GridColor(line, kind);
            yield return G(95, (int)line);
            yield return G(302, "GRIDFORMAT");
            yield return G(1, "GRIDFORMAT_BEGIN");
            yield return G(90, 0);
            yield return G(91, 1);
            yield return G(62, color.ColorIndex);

            foreach (KeyValuePair<int, string> group in MapColour(color))
            {
                yield return group;
            }

            yield return G(92, (int)GridLineWeight(line, kind));
            yield return G(340, "0");
            yield return G(93, GridVisibility(line, kind) ? 0 : 1);
            yield return G(40, "0.045");
            yield return G(309, "GRIDFORMAT_END");
        }

        /// <summary>
        /// Writes a margin set into the three cell styles of the map, where the style has one, as AutoCAD 2021's
        /// <c>HorizontalCellMargin</c> and <c>VerticalCellMargin</c> set all three: of the six of CELLMARGIN, the first and
        /// third are above and below (<paramref name="slot"/> 0), the second and fourth left and right (1).
        /// </summary>
        private void SetMapMargin(int slot, string value) =>
            ChangeMap(
                Kinds(DxfRowType.TitleRow | DxfRowType.HeaderRow | DxfRowType.DataRow, nameof(slot)),
                (entry, _) =>
                {
                    int at = entry.FindIndex(g => g.Key == 1 && g.Value.Trim() == "CELLMARGIN_BEGIN");

                    for (int i = at + 1 + slot; at >= 0 && i <= at + 3 + slot && i < entry.Count; i += 2)
                    {
                        entry[i] = G(40, value);
                    }
                }
            );

        /// <summary>
        /// Writes into the cell styles of the map, where the style has one, what the record's group of a code now gives the
        /// kinds of row: AutoCAD 2021 reads the looks of a style that has a map from the map.
        /// </summary>
        private void SetMapCells(int[] kinds, int code) => ChangeMap(kinds, (entry, row) =>
            {
                int content = entry.FindIndex(g => g.Key == 1 && g.Value.Trim() == "CONTENTFORMAT_BEGIN");
                int end = entry.FindIndex(g => g.Key == 309 && g.Value.Trim() == "CONTENTFORMAT_END");

                // The fill is the table format's colour, before the content's; the rest is in the content's.
                void Put(int mapCode, string value, int from, int to)
                {
                    int at = from < 0 || to < 0 ? -1 : entry.FindIndex(from, to - from, g => g.Key == mapCode);

                    if (at >= 0)
                    {
                        entry[at] = G(mapCode, value);
                    }
                }

                void Content(int mapCode, string value) => Put(mapCode, value, content, end);
                string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
                Model model = Peek();

                switch (code)
                {
                    case 63:
                    case 283:
                        int fill = content < 0 ? -1 : entry.FindIndex(0, content, g => g.Key == 62);

                        if (fill >= 0)
                        {
                            bool none = IsBackgroundColorNone(row);
                            DxfColor back = none ? null : BackgroundColor(row);
                            PutColour(entry, fill, none ? 257 : back.ColorIndex, back);
                        }

                        break;
                    case 170:
                        Content(94, Text((int)Alignment(row)));
                        break;
                    case 62:
                        int ink =
                            content < 0 || end < 0 ? -1 : entry.FindIndex(content, end - content, g => g.Key == 62);

                        if (ink >= 0)
                        {
                            PutColour(entry, ink, Color(row).ColorIndex, Color(row));
                        }

                        break;
                    case 7:
                        Content(340, TextStyleHandle(row));
                        break;
                    case 140:
                        Content(144, DxfTable.AsReal(TextHeight(row)));
                        break;
                    case 90:
                        Content(92, Text(Whole(model.Cell(Kind(row, nameof(code)), 90), 512)));
                        break;
                    case 91:
                        Content(93, Text(Whole(model.Cell(Kind(row, nameof(code)), 91), 0)));
                        break;
                    case 1:
                        Content(300, model.Cell(Kind(row, nameof(code)), 1) ?? string.Empty);
                        break;
                }
            });

        /// <summary>
        /// Writes the colour, lineweight and showing of lines of the kinds of row into the cell styles of the map, a line the
        /// map does not list put in among the others by its number, as AutoCAD 2021 lists only those that have looks.
        /// </summary>
        private void SetMapLines(int[] kinds, int lines) => ChangeMap(kinds, (entry, row) =>
            {
                foreach (DxfGridLineType line in MapLines)
                {
                    if ((lines & (int)line) == 0)
                    {
                        continue;
                    }

                    var made = new List<KeyValuePair<int, string>>(GridFormat(line, row));
                    string number = made[0].Value;
                    int at = entry.FindIndex(g => g.Key == 95 && g.Value.Trim() == number);

                    if (at >= 0)
                    {
                        // Its colour, lineweight and showing only: its linetype and spacing stay as they are.
                        for (int i = at + 1; i < entry.Count && entry[i].Key != 95 && entry[i].Key != 309; i++)
                        {
                            int code = entry[i].Key;

                            if (code == 62)
                            {
                                PutColour(entry, i, GridColor(line, row).ColorIndex, GridColor(line, row));
                            }
                            else if (code == 92 || code == 93)
                            {
                                entry[i] = made.Find(g => g.Key == code);
                            }
                        }

                        continue;
                    }

                    // The count of the lines (94) stands after the margins, the lines after it up to TABLEFORMAT_END.
                    int margins = entry.FindIndex(g => g.Key == 309 && g.Value.Trim() == "CELLMARGIN_END");
                    int count = margins < 0 ? -1 : entry.FindIndex(margins, g => g.Key == 94);
                    int end = entry.FindIndex(g => g.Key == 309 && g.Value.Trim() == "TABLEFORMAT_END");

                    if (count < 0 || end < count)
                    {
                        continue;
                    }

                    int before = entry.FindIndex(count, g => g.Key == 95 && Whole(g.Value, 0) > (int)line);
                    entry.InsertRange(before < 0 || before > end ? end : before, made);
                    entry[count] = G(94, Whole(entry[count].Value, 0) + 1);
                }
            });
    }
}
