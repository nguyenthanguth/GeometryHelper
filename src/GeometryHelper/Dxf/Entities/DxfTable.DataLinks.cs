using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The links of a table's cells to data, as AutoCAD's <c>Table</c> keeps them: a range of cells filled from a
    /// <see cref="DxfDataLink"/> of the drawing, the link named by the range's top left cell.
    /// </summary>
    /// <remarks>
    /// <para>
    /// AutoCAD 2021 names a link in the TABLECONTENT it keeps for the table from R2007 on, which the table's extension
    /// dictionary holds under ACAD_XREC_ROUNDTRIP, through an XRECORD of ACAD_ROUNDTRIP_2008_TABLE_ENTITY: the range's top
    /// left cell there, after its custom data, has its 92 odd, then the DATALINK's handle (340), the range's rows (93) and
    /// columns (94) and a 96, its state (90) with the flag 4 of a linked cell. AutoCAD's table F6 linked over (1, 0) to (2, 1),
    /// which it read back as (1, 0) alone, has in its TABLECONTENT 149 the cell (1, 0) of <c>90 4</c> and <c>92 1</c>,
    /// <c>340 142</c>, <c>93 1</c>, <c>94 1</c>, <c>96 1</c>, and in its ACAD_TABLE no link at all, <c>92 0</c> in every
    /// cell. That is read here, each cell of the TABLECONTENT taken as the table's of its row and column, whatever rows the
    /// TABLECONTENT has: AutoCAD 2021 read the link of (1, 0) of a table given a fourth row by a program that left its
    /// TABLECONTENT of three as it was (its 73-e), and wrote a TABLECONTENT of four rows when it saved it. A TABLECONTENT is
    /// read only for a table the drawing's ACDB_RECOMPOSE_DATA lists, as AutoCAD 2021 reads it.
    /// </para>
    /// <para>
    /// The same run straight after the 92 of a cell of the ACAD_TABLE, which the library first guessed, is read as well, as
    /// before; AutoCAD reads no link from it, and reads the cells after such a run awry (its 74-a, saved again, had them a
    /// cell along). Only a text cell (171 of 1) names a link so: a block cell's 340 names its block, whatever its 92, and a
    /// range whose top left cell comes to be a block cell, by rows or columns taken out before it, loses its link. Those
    /// links are moved and copied with their cells; a link of the TABLECONTENT moves with its cell as rows and columns are
    /// put in and taken out, the TABLECONTENT's rows and columns with them, as AutoCAD 2021 writes them. A link the drawing
    /// has no DATALINK of is read as none.
    /// </para>
    /// <para>
    /// Links are taken away as AutoCAD's <c>RemoveDataLink</c> takes them, the TABLECONTENT's cell made unlinked in place, its
    /// 92 even, its run out, and the flag 4 cleared from it and from every other cell of its range; and put in as AutoCAD's
    /// <c>SetDataLink</c> puts them, into the cell of the TABLECONTENT, to a DATALINK the drawing has
    /// (<see cref="SetDataLink(DxfCellRange, DxfDataLink)"/>). A table of no TABLECONTENT, as a program other than AutoCAD
    /// writes one, is given one from R2007 on, as AutoCAD 2021 gave one to the ezdxf table it linked.
    /// </para>
    /// </remarks>
    public sealed partial class DxfTable
    {
        private sealed class LinksSnapshot
        {
            internal LinksSnapshot(Layout layout, int edits, List<LinkedRange> links, ContentCells cells)
            {
                Layout = layout;
                Edits = edits;
                Links = links;
                Cells = cells;
            }

            internal Layout Layout { get; }

            internal int Edits { get; }

            internal List<LinkedRange> Links { get; }

            internal ContentCells Cells { get; }
        }

        // The links and cells snapshot of the layout read last, kept with it and the file's edit count.
        private LinksSnapshot _linksSnapshot;

        // The TABLECONTENT read for its links, kept while its record stands (ScanOf), so that a change of the table's own
        // record, a height or a text, does not read it again.
        private ContentCells _scanned;

        #region Data links

        /// <summary>
        /// Gets the data link that fills a cell, as AutoCAD's <c>GetDataLink(row, column)</c> gives its id: that of the linked
        /// range the cell is in, the first by its top left cell row by row; null where the cell is in none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The link, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfDataLink GetDataLink(int row, int column)
        {
            LinkedRange link = Covering(row, column, out DxfDataLink found);
            return link == null ? null : found;
        }

        /// <summary>
        /// Gets the data links of the table, as AutoCAD's <c>GetDataLink()</c> gives their ids: each once, in the order of the
        /// top left cells of their ranges, row by row; empty for a table of none.
        /// </summary>
        /// <returns>The links, a new list.</returns>
        public IReadOnlyList<DxfDataLink> GetDataLink() => LinksMeeting(null);

        /// <summary>
        /// Gets the data links of the ranges a range of cells meets, as AutoCAD's <c>GetDataLink(range)</c> gives their ids:
        /// each once, in the order of the top left cells of their ranges, row by row.
        /// </summary>
        /// <param name="range">The cells, within the table.</param>
        /// <returns>The links, a new list; empty where the range meets no linked range.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the range is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the range reaches past the table's rows or columns.</exception>
        public IReadOnlyList<DxfDataLink> GetDataLink(DxfCellRange range)
        {
            CheckRange(range, Read(), nameof(range));
            return LinksMeeting(range);
        }

        /// <summary>
        /// Gets the range of cells a cell's data link fills, as AutoCAD's <c>GetDataLinkRange</c>: from the top left cell that
        /// names the link by its rows and columns (93, 94), cut at the table's last row and column; null where the cell is in
        /// no linked range. The cell (2, 1) of a table linked over (1, 0) to (2, 1) gives that range.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>The range, or null.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public DxfCellRange GetDataLinkRange(int row, int column)
        {
            LinkedRange link = Covering(row, column, out _);
            return link == null
                ? null
                : new DxfCellRange(this, link.TopRow, link.LeftColumn, link.BottomRow, link.RightColumn);
        }

        /// <summary>
        /// Gets whether a cell is linked to data, as AutoCAD's <c>IsLinked</c>: for a range the TABLECONTENT names, its top left
        /// cell, which names the link, whatever its state; any other cell of it whose state in the TABLECONTENT (its 90) has the
        /// flag 4 of a linked cell; and any other that AutoCAD lays out from the ACAD_TABLE, its cell of the TABLECONTENT holding
        /// no content (its 95 of nought), or one whose checksum in its custom data (ACAD_ROUNDTRIP_2008_CELL_CHECKSUM) does not
        /// agree with the cell's text in the ACAD_TABLE, or the TABLECONTENT having no such cell. For a range named in the cells
        /// of the ACAD_TABLE, which AutoCAD reads no link from, every cell of it, as <see cref="GetDataLinkRange"/> finds it.
        /// AutoCAD 2021 read the library's link over (1, 0) to (2, 1), its cells of no content, as linked at all four (D28 p2),
        /// and AutoCAD's own, whose cells (1, 1), (2, 0) and (2, 1) held an empty value of the checksum of their text, as linked
        /// at (1, 0) alone (73-h); a text, a number or an empty value there, its checksum agreeing, as not linked, and
        /// disagreeing, as linked (D28b L1 to L14); a cell of the state 4 as linked (73-k), and (1, 0) of the state 0 still as
        /// linked (73-l). A cell of the state 4 in no range is linked where it holds a content, whatever its checksum, with no
        /// range and no link: AutoCAD read the title (0, 0) of Parts and (2, 1), a cell of data of no text, given it beside a
        /// range over (1, 0) to (1, 1) as linked (73-r, L13), and (0, 1), of no content, given it beside the range of 73-k, as
        /// not (73-m). A table the drawing's ACDB_RECOMPOSE_DATA does not list has no link of its TABLECONTENT.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <returns>Whether it is.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        public bool IsLinked(int row, int column)
        {
            // The cells of a linked state are read with the links Covering reads.
            LinkedRange link = Covering(row, column, out _);
            ContentCells cells = System.Threading.Volatile.Read(ref _linksSnapshot)?.Cells;

            if (link != null)
            {
                return link.Cell == null
                    || (link.TopRow == row && link.LeftColumn == column)
                    || (cells != null && cells.Flagged.ContainsKey((row, column)))
                    || !HeldAsWritten(cells, row, column);
            }

            return cells != null && cells.Filled.Contains((row, column));
        }

        /// <summary>
        /// Whether AutoCAD takes a cell of the TABLECONTENT as it is written, read with the links: it holds a content, and its
        /// checksum, where its custom data has one, agrees with the cell's text in the ACAD_TABLE (that of a block cell nought).
        /// </summary>
        private bool HeldAsWritten(ContentCells cells, int row, int column)
        {
            if (cells == null || row >= cells.At.Count || column >= cells.At[row].Count)
            {
                return false;
            }

            ContentSource groups = cells.Groups;
            int at = cells.At[row][column] + 1;
            string checksum = null;

            while (
                at < groups.Count
                && !(groups.Is(at, 309, "DATAMAP_END") || groups.Is(at, 309, "LINKEDTABLEDATACELL_END"))
            )
            {
                if (groups.Is(at, 300, "ACAD_ROUNDTRIP_2008_CELL_CHECKSUM"))
                {
                    for (int k = at + 1; k < groups.Count && groups.Code(k) != 304 && checksum == null; k++)
                    {
                        checksum = groups.Code(k) == 140 ? groups.Value(k) : null;
                    }
                }

                at++;
            }

            if (!HoldsContent(groups, cells.At[row][column] + 1))
            {
                return false;
            }

            if (checksum == null)
            {
                return true;
            }

            Layout layout = Read();
            int index = row * layout.Columns + column;
            string text =
                index < layout.CellStart.Count && IsTextCell(layout.Groups.List, layout.CellStart[index])
                    ? DxfReader.Decode(layout.CellAt(row, column).Text())
                    : string.Empty;
            return Numbers.TryRead(checksum, out double read) && read == ChecksumOf(text);
        }

        /// <summary>
        /// Whether the cell of a TABLECONTENT whose state stands at a place among its groups holds a content: the count (95)
        /// after its custom data, its 92 and the run of its link, above nought.
        /// </summary>
        private static bool HoldsContent(ContentSource groups, int stateAt)
        {
            int at = stateAt;

            while (
                at < groups.Count
                && !(groups.Is(at, 309, "DATAMAP_END") || groups.Is(at, 309, "LINKEDTABLEDATACELL_END"))
            )
            {
                at++;
            }

            if (at >= groups.Count || !groups.Is(at, 309, "DATAMAP_END"))
            {
                return false;
            }

            at++;

            while (
                at < groups.Count
                && (
                    groups.Code(at) == 92
                    || groups.Code(at) == 340
                    || groups.Code(at) == 93
                    || groups.Code(at) == 94
                    || groups.Code(at) == 96
                )
            )
            {
                at++;
            }

            return at < groups.Count
                && groups.Code(at) == 95
                && long.TryParse(
                    groups.Value(at).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out long contents
                )
                && contents > 0;
        }

        /// <summary>
        /// Takes every data link of the table away, as AutoCAD's <c>RemoveDataLink()</c>: each top left cell's link groups
        /// taken out and its 92 made even, in the TABLECONTENT, where the flag 4 of a linked cell is cleared too from the state
        /// of every cell of the range, and in the cells of the ACAD_TABLE, in one writing of each record. AutoCAD 2021 read the
        /// cell (2, 1) of a range linked over (1, 0) to (2, 1), left with its state 4 when the link was taken away, as linked
        /// with no range, and saved it so (its 73-n); no cell of the range is left so. A cell of the flag 4 outside every
        /// range, which AutoCAD reads as not linked (73-m), is left as it is. The DATALINK let go of stays in the drawing, in the
        /// dictionary of data links, named or anonymous (<see cref="DxfDataLinkOption.Anonymous"/>), as AutoCAD 2021's
        /// <c>RemoveDataLink</c> keeps it, the table and what it owns taken out of the objects it lists itself tied to (its
        /// 94 and their 330s): AutoCAD's link of the table F6 alone, <c>94 2</c>, <c>330 F6</c>, <c>330 149</c>, comes out
        /// <c>94 0</c>. The cells keep what they hold. Nothing where the table has none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the table has links and is erased.</exception>
        public void RemoveDataLink()
        {
            Layout layout = ReadToWrite();
            KeepContent();
            List<LinkedRange> before = AllLinks(layout, out ContentCells read);
            WriteLinks(layout, new List<LinkedRange>());
            TakeOutOfContent(before.FindAll(l => l.Cell != null), read?.Flagged);
            KeepFormulas(before);
            LetGo(Handles(before));
        }

        /// <summary>
        /// Takes away the data link of the range a cell is in, as AutoCAD's <c>RemoveDataLink(row, column)</c>, as
        /// <see cref="RemoveDataLink()"/> takes every one away, the flag 4 cleared from every cell of the range: the first range by
        /// its top left cell, row by row, that holds the cell. Nothing where it is in none.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the cell is linked and the table is erased.</exception>
        public void RemoveDataLink(int row, int column)
        {
            Layout layout = ReadToWrite();
            layout.CellOf(row, column);
            KeepContent();
            List<LinkedRange> before = AllLinks(layout, out ContentCells read);
            LinkedRange taken = before.Find(l => l.Holds(row, column));

            if (taken == null)
            {
                return;
            }

            if (taken.Cell != null)
            {
                TakeOutOfContent(new List<LinkedRange> { taken }, read.Flagged);
            }
            else
            {
                WriteLinks(layout, before.FindAll(l => l.Cell == null && !ReferenceEquals(l, taken)));
            }

            KeepFormulas(new List<LinkedRange> { taken });
            LetGo(Handles(before));
        }

        /// <summary>
        /// Links a cell to a data link of the drawing, as AutoCAD's <c>SetDataLink(row, column, id, update)</c>: the range of
        /// that one cell linked, as <see cref="SetDataLink(DxfCellRange, DxfDataLink)"/> links one.
        /// </summary>
        /// <param name="row">The row, from nought.</param>
        /// <param name="column">The column, from nought.</param>
        /// <param name="dataLink">The link, one of the table's drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the link is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the cell is not one of the table's.</exception>
        /// <exception cref="ArgumentException">Thrown when the link is not one of the table's drawing, or is erased.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased, is of a drawing before R2007, has a
        /// TABLECONTENT with no such cell, or the cell is in a range linked otherwise.</exception>
        public void SetDataLink(int row, int column, DxfDataLink dataLink)
        {
            Read().CellOf(row, column);
            SetDataLink(new DxfCellRange(row, column, row, column), dataLink);
        }

        /// <summary>
        /// Links a range of cells to a data link of the drawing, as AutoCAD's <c>SetDataLink(range, id, update)</c> puts one in:
        /// in the TABLECONTENT AutoCAD keeps for the table, the range's top left cell given the flag 4 of a linked cell in its
        /// state, its 92 after its custom data made odd and the run after it AutoCAD writes, the DATALINK's handle (340), the
        /// range's rows (93) and columns (94) and <c>96 1</c>; the DATALINK tied to the table and to its TABLECONTENT, their
        /// handles (330) put after those it is tied to already and its count (94) made to agree. AutoCAD 2021 linked the table F6
        /// at (1, 0) so: its TABLECONTENT 187's cell (1, 0) of <c>90 4</c>, <c>92 1</c>, <c>340 142</c>, <c>93 1</c>,
        /// <c>94 1</c>, <c>96 1</c>, and the DATALINK 142 of <c>94 2</c>, <c>330 F6</c>, <c>330 187</c>; it took the cells of
        /// the ACAD_TABLE where the checksum of the TABLECONTENT's did not agree with them, and kept the link (its 73-d). The
        /// cells keep what they hold: the library does not read the link's source, so its data come in when AutoCAD updates the
        /// link, as <c>update</c> asks AutoCAD to. Nothing where the range is linked so already. A table of no TABLECONTENT, as a
        /// program other than AutoCAD writes one, is given one first, as AutoCAD 2021 gave the ezdxf table of its 73 one when
        /// it linked it: an XRECORD of ACAD_ROUNDTRIP_2008_TABLE_ENTITY under ACAD_XREC_ROUNDTRIP in its extension dictionary,
        /// the TABLECONTENT of its columns and rows, each cell of no content, the table and its style listed in
        /// ACDB_RECOMPOSE_DATA, without which AutoCAD reads no TABLECONTENT, and the class TABLECONTENT; AutoCAD 2021 read the
        /// library's link of (1, 0) so made, in R2018 and R2007. A range of several cells so linked, its cells of no content,
        /// AutoCAD reads linked at every cell, as <see cref="IsLinked"/> does. A table whose TABLECONTENT the drawing's
        /// ACDB_RECOMPOSE_DATA does not list is listed there, the record made where it has none, as AutoCAD reads no link of
        /// another; the links its TABLECONTENT names read from then on, and a range that meets one is refused.
        /// </summary>
        /// <param name="range">The cells, within the table.</param>
        /// <param name="dataLink">The link, one of the table's drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the range or the link is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the range reaches past the table's rows or columns.</exception>
        /// <exception cref="ArgumentException">Thrown when the link is not one of the table's drawing, or is erased.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the table is erased; when it is of a drawing before R2007,
        /// which holds no TABLECONTENT, or its record does not hold its cells, heights and widths; when its TABLECONTENT has no
        /// cell at the range's top left; or when the range meets a range linked otherwise, which is to be taken away first
        /// (<see cref="RemoveDataLink(int, int)"/>).</exception>
        public void SetDataLink(DxfCellRange range, DxfDataLink dataLink)
        {
            CheckRange(range, Read(), nameof(range));

            if (dataLink == null)
            {
                throw new ArgumentNullException(nameof(dataLink));
            }

            CheckEditable();

            if (!IsResident || !ReferenceEquals(LinkObject(dataLink.Handle), dataLink))
            {
                throw new ArgumentException(
                    "The data link " + dataLink + " is not one of the table's drawing, or is erased.",
                    nameof(dataLink)
                );
            }

            MergeAsLoaded();
            KeepContent();

            // A TABLECONTENT ACDB_RECOMPOSE_DATA does not list is listed with the link, and the links it names then read with it.
            bool listed = ContentItem() == null || Listed();

            foreach (LinkedRange link in listed ? CurrentLinks() : AllLinks(Read(), out _, unlisted: true))
            {
                if (LinkObject(link.Handle) == null || !Meets(link.Range, range))
                {
                    continue;
                }

                if (
                    link.Cell != null
                    && string.Equals(link.Handle, dataLink.Handle, StringComparison.OrdinalIgnoreCase)
                    && link.Range.Equals(range)
                )
                {
                    return;
                }

                throw new InvalidOperationException(
                    "The cells "
                        + range
                        + " meet the cells "
                        + link.Range
                        + " linked already: take that link away first, with RemoveDataLink."
                );
            }

            DxfItem content = ContentItem() ?? NewContent();
            ContentSource groups = ContentGroups(content, true, out ContentFlat flat);
            int begin = ContentCellAt(groups, range.TopRow, range.LeftColumn);
            int end = begin + 1;

            while (
                begin >= 0
                && end < groups.Count
                && !(groups.Is(end, 309, "DATAMAP_END") || groups.Is(end, 309, "LINKEDTABLEDATACELL_END"))
            )
            {
                end++;
            }

            if (
                begin < 0
                || end + 1 >= groups.Count
                || !groups.Is(end, 309, "DATAMAP_END")
                || groups.Code(end + 1) != 92
            )
            {
                throw new InvalidOperationException(
                    "The TABLECONTENT of the table "
                        + Handle
                        + " has no cell ("
                        + range.TopRow.ToString(CultureInfo.InvariantCulture)
                        + ", "
                        + range.LeftColumn.ToString(CultureInfo.InvariantCulture)
                        + ") with a 92 after its custom data, as AutoCAD writes one, to name the link in."
                );
            }

            // From the cell's state to the end: the state given the flag 4, the 92 made odd, its run, if any, made the link's. The
            // cell's own groups are changed where the TABLECONTENT is kept with its cells, and the record is written by copying
            // the bytes of the others; else every group from the cell's state on is read and written again.
            int flagAt = groups.Code(begin + 1) == 90 ? begin + 1 : -1;
            int from = flagAt >= 0 ? flagAt : end + 1;
            int heldFrom = -1;
            int heldTo = -1;
            ContentGridCell held = flat == null ? null : flat.CellAt(from, out heldFrom, out heldTo);

            if (held != null && end + 1 < heldTo)
            {
                List<KeyValuePair<int, string>> own = held.Groups;
                List<KeyValuePair<int, string>> changed = own.GetRange(from - heldFrom, heldTo - from);
                PutLink(changed, end + 1 - from, flagAt >= 0, dataLink.Handle, range);

                if (!SameGroups(changed, own, from - heldFrom))
                {
                    _contentBytes = null;
                    _scanned = null;
                    own.RemoveRange(from - heldFrom, own.Count - (from - heldFrom));
                    own.AddRange(changed);
                    held.Dirty = true;
                    WriteContent(content, flat.Kept);
                }
            }
            else
            {
                List<KeyValuePair<int, string>> tail = Item
                    .File.TailOf(content, from)
                    .ConvertAll(g => new KeyValuePair<int, string>(g.TypeCode, g.Value));
                PutLink(tail, end + 1 - from, flagAt >= 0, dataLink.Handle, range);
                Item.File.ReplaceTail(content, from, tail);
            }

            TieTo(dataLink.Handle, content.Handle);

            if (!listed)
            {
                Recompose(StyleHandle());
            }
        }

        /// <summary>
        /// Gives each text cell of the ranges let go of whose field (344) names no record of the file the formula its field in
        /// the TABLECONTENT holds, written in the cell as <see cref="SetFormula"/> writes one. AutoCAD 2021 wrote the formula of
        /// its linked cell (1, 0) in the TABLECONTENT alone, the cell's 344 192 of no record, and read no formula there once the
        /// link was taken away (its 78-b): an unlinked cell it reads from the ACAD_TABLE, where the checksum of the TABLECONTENT's
        /// cell does not agree with it, and so it read the formula only of a cell that held one of its own (its 78-c).
        /// </summary>
        private void KeepFormulas(List<LinkedRange> links)
        {
            if (!IsResident)
            {
                return;
            }

            foreach (LinkedRange link in links)
            {
                for (int row = link.TopRow; row <= link.BottomRow; row++)
                {
                    for (int column = link.LeftColumn; column <= link.RightColumn; column++)
                    {
                        Layout layout = Read();
                        int k = row * layout.Columns + column;
                        string handle =
                            k < layout.CellStart.Count && IsTextCell(layout.Groups.List, layout.CellStart[k])
                                ? Cell(row, column).Head(344)?.Trim()
                                : null;

                        if (string.IsNullOrEmpty(handle) || Item.File.ObjectItem(handle) != null)
                        {
                            continue;
                        }

                        string field = ContentFieldOf(row, column);
                        string formula = field == null ? null : FormulaOf(Item.File, field, true);

                        if (formula != null)
                        {
                            WriteFormula(row, column, "\\AcExpr (" + formula.Substring(1) + ")");
                        }
                    }
                }
            }
        }

        /// <summary>Whether a range of the table's cells names the DATALINK of a handle.</summary>
        internal bool LinksTo(string handle)
        {
            foreach (LinkedRange link in CurrentLinks())
            {
                if (string.Equals(link.Handle, handle?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The first linked range, by its top left cell row by row, that holds a cell and whose DATALINK the drawing has; null where none does.</summary>
        private LinkedRange Covering(int row, int column, out DxfDataLink found)
        {
            Read().CellOf(row, column);
            found = null;

            foreach (LinkedRange link in CurrentLinks())
            {
                if (link.Holds(row, column) && (found = LinkObject(link.Handle)) != null)
                {
                    return link;
                }
            }

            return null;
        }

        /// <summary>The DATALINKs of the ranges a range meets, or of every range for null, each once, by their top left cells row by row.</summary>
        private IReadOnlyList<DxfDataLink> LinksMeeting(DxfCellRange range)
        {
            var found = new List<DxfDataLink>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (LinkedRange link in CurrentLinks())
            {
                DxfDataLink value =
                    (range == null || Meets(link.Range, range)) && !seen.Contains(link.Handle)
                        ? LinkObject(link.Handle)
                        : null;

                if (value != null && seen.Add(link.Handle))
                {
                    found.Add(value);
                }
            }

            return found.AsReadOnly();
        }

        /// <summary>The DATALINK of a handle in the table's drawing; null where it has none, or it is erased.</summary>
        private DxfDataLink LinkObject(string handle)
        {
            DxfItem item = IsResident ? Item.File.ObjectItem(handle) : null;
            return item == null || item.IsRemoved || item.Type != "DATALINK" ? null : OfObject(item) as DxfDataLink;
        }

        /// <summary>The links of the record and of its TABLECONTENT as they stand, read once for them while the file is not changed.</summary>
        private List<LinkedRange> CurrentLinks()
        {
            Layout layout = Read();
            int edits = IsResident ? Item.File.EditCount : 0;
            LinksSnapshot cached = System.Threading.Volatile.Read(ref _linksSnapshot);

            if (cached == null || !ReferenceEquals(layout, cached.Layout) || edits != cached.Edits)
            {
                List<LinkedRange> links = AllLinks(layout, out ContentCells cells);
                cached = new LinksSnapshot(layout, edits, links, cells);
                System.Threading.Volatile.Write(ref _linksSnapshot, cached);
            }

            return cached.Links;
        }

        /// <summary>
        /// The links of the table, those its TABLECONTENT names and those its cells name, by their top left cells row by row, a
        /// link of the TABLECONTENT before one of the cells at the same cell, then by their bottom right cells and handles; the
        /// TABLECONTENT as it was read for them, with the cells whose state has the flag 4 of a linked cell and where their
        /// states stand, those of them holding a content, and where each cell begins, in <paramref name="cells"/>, which is not to
        /// be changed (null where the table has no TABLECONTENT, or ACDB_RECOMPOSE_DATA does not list it). The TABLECONTENT of a
        /// table ACDB_RECOMPOSE_DATA does not list names none, unless asked for whatever it lists.
        /// </summary>
        private List<LinkedRange> AllLinks(Layout layout, out ContentCells cells, bool unlisted = false)
        {
            List<LinkedRange> links = ContentLinks(layout, out cells, unlisted);
            links.AddRange(Links(layout));
            links.Sort(
                (a, b) =>
                {
                    int by = a.TopRow.CompareTo(b.TopRow);
                    by = by != 0 ? by : a.LeftColumn.CompareTo(b.LeftColumn);
                    by = by != 0 ? by : (a.Cell == null).CompareTo(b.Cell == null);
                    by = by != 0 ? by : a.BottomRow.CompareTo(b.BottomRow);
                    by = by != 0 ? by : a.RightColumn.CompareTo(b.RightColumn);
                    return by != 0 ? by : string.CompareOrdinal(a.Handle, b.Handle);
                }
            );
            return links;
        }

        /// <summary>The handles of links, each once, in their order.</summary>
        private static List<string> Handles(List<LinkedRange> links)
        {
            var handles = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (LinkedRange link in links)
            {
                if (seen.Add(link.Handle))
                {
                    handles.Add(link.Handle);
                }
            }

            return handles;
        }

        /// <summary>
        /// Writes the links given into the text cells in one writing of the record: each top left cell of one naming it, every
        /// other text cell naming none; a block cell, and a cell that holds what it is to, as it is. Nothing is written where
        /// the record comes out the same.
        /// </summary>
        private void WriteLinks(Layout layout, IList<LinkedRange> links)
        {
            DxfDimGroups g = layout.Groups;
            LinkedRange[] anchored = Anchors(layout.CellStart.Count, layout.Columns, links);
            int first = layout.CellStart.Count > 0 ? layout.CellStart[0] : layout.CellsEnd;
            var list = new List<KeyValuePair<int, string>>(g.List.Count + 5 * links.Count);

            for (int i = 0; i < first; i++)
            {
                list.Add(g.List[i]);
            }

            for (int k = 0; k < layout.CellStart.Count; k++)
            {
                int from = layout.CellStart[k];
                int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                List<KeyValuePair<int, string>> cell = g.List.GetRange(from, to - from);
                list.AddRange(IsTextCell(cell, 0) ? Linked(cell, anchored[k]) : cell);
            }

            for (int i = layout.CellsEnd; i < g.List.Count; i++)
            {
                list.Add(g.List[i]);
            }

            g.List.Clear();
            g.List.AddRange(list);

            if (!g.Same())
            {
                CheckEditable();
                g.Write(Order);
            }
        }

        /// <summary>
        /// Takes the table out of the list of the objects each DATALINK the cells let go of is tied to, as AutoCAD 2021's
        /// <c>RemoveDataLink</c> takes it out: the count (94) after the link's status and the handles (330) that follow it, the
        /// table's own and those of what it owns, through its extension dictionary, at any depth (AutoCAD's TABLECONTENT of the
        /// table), left out, every other kept, the count made to agree. A link this table still names is left as it is, and so
        /// is the rest of the link, its 360 and its custom data. AutoCAD's link tied to the table F6 alone, <c>94 2</c>,
        /// <c>330 F6</c>, <c>330 149</c>, comes out <c>94 0</c>.
        /// </summary>
        private void LetGo(List<string> dropped)
        {
            if (!IsResident || dropped.Count == 0)
            {
                return;
            }

            DxfFile file = Item.File;
            var held = new HashSet<string>(Handles(CurrentLinks()), StringComparer.OrdinalIgnoreCase);

            foreach (string handle in dropped)
            {
                DxfItem item = held.Contains(handle) ? null : file.ObjectItem(handle);

                if (item == null || item.IsRemoved || item.Type != "DATALINK")
                {
                    continue;
                }

                IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(item);
                int count = TargetsAt(groups);

                if (count < 0)
                {
                    continue;
                }

                List<DxfTypedValue> tail = file.TailOf(item, count);
                var kept = new List<KeyValuePair<int, string>>();
                int next = 1;

                while (next < tail.Count && tail[next].TypeCode == 330)
                {
                    if (!OwnedByThis(file, tail[next].Value))
                    {
                        kept.Add(new KeyValuePair<int, string>(330, tail[next].Value));
                    }

                    next++;
                }

                if (kept.Count == next - 1)
                {
                    continue;
                }

                kept.Insert(0, new KeyValuePair<int, string>(94, kept.Count.ToString(CultureInfo.InvariantCulture)));

                for (int k = next; k < tail.Count; k++)
                {
                    kept.Add(new KeyValuePair<int, string>(tail[k].TypeCode, tail[k].Value));
                }

                file.ReplaceTail(item, count, kept);
            }
        }

        /// <summary>
        /// Ties the DATALINK of a handle to the table and to its TABLECONTENT, as AutoCAD 2021's <c>SetDataLink</c> ties it: each
        /// handle (330) it does not list yet put after those it does, the count (94) made to agree, the rest of the link kept as
        /// it is. A link of no such list is left as it is.
        /// </summary>
        private void TieTo(string link, string content)
        {
            DxfFile file = Item.File;
            DxfItem item = file.ObjectItem(link);
            int count = TargetsAt(file.GroupsOf(item));

            if (count < 0)
            {
                return;
            }

            List<DxfTypedValue> tail = file.TailOf(item, count);
            var tied = new List<KeyValuePair<int, string>>();
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int next = 1;

            while (next < tail.Count && tail[next].TypeCode == 330)
            {
                tied.Add(new KeyValuePair<int, string>(330, tail[next].Value));
                listed.Add(tail[next].Value.Trim());
                next++;
            }

            int before = tied.Count;

            foreach (string handle in new[] { Handle, content })
            {
                if (listed.Add(handle))
                {
                    tied.Add(new KeyValuePair<int, string>(330, handle));
                }
            }

            if (tied.Count == before)
            {
                return;
            }

            tied.Insert(0, new KeyValuePair<int, string>(94, tied.Count.ToString(CultureInfo.InvariantCulture)));

            for (int k = next; k < tail.Count; k++)
            {
                tied.Add(new KeyValuePair<int, string>(tail[k].TypeCode, tail[k].Value));
            }

            file.ReplaceTail(item, count, tied);
        }

        /// <summary>
        /// Where the count of the objects a DATALINK is tied to stands among its groups: the first 94 of AcDbDataLink, after its
        /// status (304); -1 where it has none.
        /// </summary>
        private static int TargetsAt(IReadOnlyList<DxfTypedValue> groups)
        {
            bool braced = false;
            bool own = false;

            for (int i = 0; i < groups.Count; i++)
            {
                int code = groups[i].TypeCode;

                if (code == 102)
                {
                    braced = groups[i].Value.Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && code == 100)
                {
                    own = groups[i].Value.Trim() == "AcDbDataLink";
                }
                else if (own && code == 94)
                {
                    return i;
                }
                else if (code >= 1000)
                {
                    break;
                }
            }

            return -1;
        }

        /// <summary>Whether a handle is the table's, or that of an object it owns at any depth, its owners followed up (330), sixteen deep at most.</summary>
        private bool OwnedByThis(DxfFile file, string handle)
        {
            string at = handle?.Trim();

            for (int depth = 0; depth < 16 && !string.IsNullOrEmpty(at); depth++)
            {
                if (string.Equals(at, Handle, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                DxfItem owner = file.ObjectItem(at);
                at = owner == null || owner.IsRemoved ? null : file.OwnerOf(owner)?.Trim();
            }

            return false;
        }

        /// <summary>
        /// Erases the DATALINKs of handles given that the cells let go of, each with what it owns, where it is anonymous: a named
        /// one, one this table still names, or one that any other record of the file points at (another table, a copy of this
        /// one), the dictionary that holds it and the link itself aside, is left. The file is read once for them all.
        /// </summary>
        private void EraseLinks(IEnumerable<string> dropped)
        {
            if (!IsResident)
            {
                return;
            }

            DxfFile file = Item.File;
            HashSet<string> held = null;
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<DxfItem>();
            var handles = new List<string>();
            var aside = new List<string>();

            foreach (string given in dropped)
            {
                string handle = given?.Trim();

                if (string.IsNullOrEmpty(handle) || !taken.Add(handle))
                {
                    continue;
                }

                // The links of the table as it stands now, read once, and only where a link was let go of.
                held = held ?? new HashSet<string>(Handles(CurrentLinks()), StringComparer.OrdinalIgnoreCase);

                if (held.Contains(handle))
                {
                    continue;
                }

                DxfItem item = file.ObjectItem(handle);

                if (
                    item != null
                    && !item.IsRemoved
                    && item.Type == "DATALINK"
                    && OfObject(item) is DxfDataLink link
                    && (link.DataLinkOption & DxfDataLinkOption.Anonymous) != 0
                )
                {
                    items.Add(item);
                    handles.Add(handle);
                    aside.Add(handle);
                    aside.Add(file.OwnerOf(item));
                }
            }

            if (items.Count == 0)
            {
                return;
            }

            Dictionary<string, string> pointed = file.PointedAmong(handles, aside, new string[0], out _);

            for (int k = 0; k < items.Count; k++)
            {
                if (!pointed.ContainsKey(handles[k]) && !items[k].IsRemoved)
                {
                    DxfDBDictionary.EraseFromOwner(OfObject(items[k]), file);
                }
            }
        }

        #endregion

        #region The links of the TABLECONTENT

        /// <summary>
        /// The links the TABLECONTENT of the table names, by their cells row by row: each cell whose 92 after its custom data is
        /// odd and followed by a handle (340), its range of the rows (93) and columns (94) after it, one where it gives none, cut
        /// at the table's last row and column; none where the table has no TABLECONTENT. A cell is the table's of its row and
        /// column, whatever rows or columns the TABLECONTENT has, as AutoCAD 2021 read its link of (1, 0) in a table of four rows
        /// whose TABLECONTENT had three (its 73-e); one past the table's last row or column names none. The TABLECONTENT as it
        /// was read is given in <paramref name="scan"/> (<see cref="ScanOf"/>): each cell whose state (the 90 after its
        /// LINKEDTABLEDATACELL_BEGIN) has the flag 4 of a linked cell with where its state stands among the record's groups, and
        /// those of them that hold a content, and where each cell begins; null where the table has no TABLECONTENT, or the
        /// drawing's ACDB_RECOMPOSE_DATA does not list it, as AutoCAD 2021 read no link of its own 73 with that record taken out,
        /// or listing its table style alone, or nothing, and read it listing the table alone (D28 d05, D28b R1 to R3);
        /// <paramref name="unlisted"/> reads them whatever the record lists.
        /// </summary>
        private List<LinkedRange> ContentLinks(Layout layout, out ContentCells scan, bool unlisted = false)
        {
            var links = new List<LinkedRange>();
            DxfItem content = IsResident ? ContentItem() : null;
            scan = null;

            if (content == null || (!unlisted && !Listed()))
            {
                return links;
            }

            scan = ScanOf(content);

            foreach (ContentCell cell in scan.Cells)
            {
                if (cell.Row < layout.Rows && cell.Column < layout.Columns)
                {
                    links.Add(
                        new LinkedRange(
                            cell.Row,
                            cell.Column,
                            (int)Math.Min(layout.Rows - 1, cell.Row + cell.Rows - 1),
                            (int)Math.Min(layout.Columns - 1, cell.Column + cell.Columns - 1),
                            cell.Handle,
                            cell
                        )
                    );
                }
            }

            return links;
        }

        /// <summary>
        /// The TABLECONTENT of the table read for its links, the cells that name one, where each cell and each state of a linked
        /// cell stand among its groups, and which of them hold a content. Kept while the record stands (the same bytes in the
        /// same place), so that a height, a text or a style set in the table's own record, which leaves the TABLECONTENT as it is,
        /// does not read it again; read from the cells the table keeps of it where it keeps them (<see cref="ContentFlat"/>),
        /// whose cells not read are looked at in their bytes. What is kept is not to be changed.
        /// </summary>
        private ContentCells ScanOf(DxfItem content)
        {
            DxfFile.Rec record = Item.File.RecordAt(content, 0);

            if (_scanned != null && _scanned.Holds(content, record))
            {
                return _scanned;
            }

            ContentSource groups = ContentGroups(content, false, out _);
            var scan = new ContentCells(content, record) { Groups = groups };
            var widths = new List<int>();

            for (int i = groups.Next(0, groups.Count, 1); i < groups.Count; i = groups.Next(i + 1, groups.Count, 1))
            {
                if (groups.Is(i, 1, "LINKEDTABLEDATAROW_BEGIN"))
                {
                    widths.Add(0);
                    scan.At.Add(new List<int>());
                }
                else if (groups.Is(i, 1, "LINKEDTABLEDATACELL_BEGIN") && widths.Count > 0)
                {
                    int row = widths.Count - 1;
                    int column = widths[row]++;
                    scan.At[row].Add(i);

                    if (
                        i + 1 < groups.Count
                        && groups.Code(i + 1) == 90
                        && int.TryParse(
                            groups.Value(i + 1).Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int state
                        )
                        && (state & 4) != 0
                    )
                    {
                        scan.Flagged[(row, column)] = i + 1;

                        if (HoldsContent(groups, i + 1))
                        {
                            scan.Filled.Add((row, column));
                        }
                    }

                    i = ReadCell(groups, i, row, column, scan.Cells);
                }
            }

            _scanned = scan;
            return scan;
        }

        /// <summary>
        /// The field of a cell's first content in the TABLECONTENT of the table (its content of type 2 and the 340 after it),
        /// where AutoCAD keeps a formula, the cell taken by its row and column as <see cref="ContentLinks"/> takes it; null where
        /// the table has no TABLECONTENT, the TABLECONTENT has no such cell, or the cell's first content is no field.
        /// </summary>
        private string ContentFieldOf(int row, int column)
        {
            DxfItem content = ContentItem();

            if (content == null)
            {
                return null;
            }

            ContentSource groups = ContentGroups(content, false, out _);
            int begin = ContentCellAt(groups, row, column);

            if (begin < 0)
            {
                return null;
            }

            // The cell's first content after its 92: CONTENT, CELLCONTENT_BEGIN, its type 2 of a field, the field.
            int at = begin + 1;

            while (
                at < groups.Count
                && !groups.Is(at, 309, "LINKEDTABLEDATACELL_END")
                && !groups.Is(at, 1, "CELLCONTENT_BEGIN")
            )
            {
                at++;
            }

            return
                at + 2 < groups.Count
                && groups.Code(at) == 1
                && groups.Code(at + 1) == 90
                && groups.Value(at + 1).Trim() == "2"
                && groups.Code(at + 2) == 340
                ? groups.Value(at + 2).Trim()
                : null;
        }

        /// <summary>Where the cell of a row and a column of a TABLECONTENT begins among its groups (its LINKEDTABLEDATACELL_BEGIN); -1 where it has no such cell.</summary>
        private static int ContentCellAt(ContentSource groups, int row, int column)
        {
            int rows = -1;
            int columns = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups.Code(i) != 1)
                {
                    continue;
                }

                if (groups.Is(i, 1, "LINKEDTABLEDATAROW_BEGIN"))
                {
                    rows++;
                    columns = 0;
                }
                else if (rows >= 0 && groups.Is(i, 1, "LINKEDTABLEDATACELL_BEGIN"))
                {
                    if (rows > row)
                    {
                        return -1;
                    }

                    if (rows == row && columns == column)
                    {
                        return i;
                    }

                    columns++;
                }
            }

            return -1;
        }

        /// <summary>
        /// Reads a cell of a TABLECONTENT from its LINKEDTABLEDATACELL_BEGIN: its state (the 90 after it), and the 92 after the
        /// end of its custom data (DATAMAP_END) with the run of its link where that is odd; a cell that names a link is added.
        /// Gives where the reading stopped, its custom data's end or the cell's.
        /// </summary>
        private static int ReadCell(ContentSource groups, int begin, int row, int column, List<ContentCell> cells)
        {
            int flagAt = begin + 1 < groups.Count && groups.Code(begin + 1) == 90 ? begin + 1 : -1;
            int end = begin + 1;

            while (
                (end = groups.Next(end, groups.Count, 309)) < groups.Count
                && !(groups.Is(end, 309, "DATAMAP_END") || groups.Is(end, 309, "LINKEDTABLEDATACELL_END"))
            )
            {
                end++;
            }

            int at = end + 1;

            if (
                end >= groups.Count
                || !groups.Is(end, 309, "DATAMAP_END")
                || at >= groups.Count
                || groups.Code(at) != 92
                || !int.TryParse(
                    groups.Value(at).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int linked
                )
                || (linked & 1) == 0
                || at + 1 >= groups.Count
                || groups.Code(at + 1) != 340
                || groups.Value(at + 1).Trim().Length == 0
            )
            {
                return end;
            }

            int next = at + 1;

            foreach (int code in new[] { 340, 93, 94, 96 })
            {
                next += next < groups.Count && groups.Code(next) == code ? 1 : 0;
            }

            long rows = at + 2 < next && groups.Code(at + 2) == 93 ? Count(groups.Value(at + 2)) : 1;
            int wideAt = at + 2 < next && groups.Code(at + 2) == 93 ? at + 3 : at + 2;
            long wide = wideAt < next && groups.Code(wideAt) == 94 ? Count(groups.Value(wideAt)) : 1;
            cells.Add(new ContentCell(row, column, flagAt, at, next - at - 1, groups.Value(at + 1).Trim(), rows, wide));
            return end;
        }

        /// <summary>
        /// Whether the drawing's ACDB_RECOMPOSE_DATA, an XRECORD of its named object dictionary, lists the table among its 330s,
        /// as AutoCAD 2021 lists every table it keeps a TABLECONTENT for and reads the TABLECONTENT of no other.
        /// </summary>
        private bool Listed()
        {
            DxfFile file = Item.File;
            DxfDBDictionary root = file.Database?.NamedObjectsDictionary;
            DxfDBObject held =
                root != null && root.Contains("ACDB_RECOMPOSE_DATA") ? root.GetAt("ACDB_RECOMPOSE_DATA") : null;

            if (held == null || held.Item.Type != "XRECORD")
            {
                return false;
            }

            bool own = false;

            foreach (DxfTypedValue group in file.GroupsOf(held.Item))
            {
                if (group.TypeCode == 100)
                {
                    own = group.Value.Trim() == "AcDbXrecord";
                }
                else if (
                    own
                    && group.TypeCode == 330
                    && string.Equals(group.Value.Trim(), Handle, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The cells of a TABLECONTENT as read for its links (<see cref="ScanOf"/>): its groups, where each cell begins, row by
        /// row, which cells name a link, which have the flag 4 of a linked cell in their state (<see cref="Flagged"/>, with where
        /// the state stands) and which of those hold a content (<see cref="Filled"/>), of the record it was read from.
        /// </summary>
        private sealed class ContentCells
        {
            private readonly DxfItem _content;
            private readonly DxfFile.Rec _record;

            internal ContentCells(DxfItem content, DxfFile.Rec record)
            {
                _content = content;
                _record = record;
            }

            internal ContentSource Groups { get; set; }

            internal List<List<int>> At { get; } = new List<List<int>>();

            /// <summary>The cells that name a link, row by row, cut at no row or column of the table.</summary>
            internal List<ContentCell> Cells { get; } = new List<ContentCell>();

            internal Dictionary<(int, int), int> Flagged { get; } = new Dictionary<(int, int), int>();

            internal HashSet<(int, int)> Filled { get; } = new HashSet<(int, int)>();

            /// <summary>Whether the cells were read from this record as it stands: its very bytes.</summary>
            internal bool Holds(DxfItem content, DxfFile.Rec record) =>
                ReferenceEquals(_content, content)
                && ReferenceEquals(_record.Bytes, record.Bytes)
                && _record.Start == record.Start
                && _record.End == record.End;
        }

        /// <summary>
        /// The TABLECONTENT AutoCAD keeps for the table: the one the XRECORD of ACAD_ROUNDTRIP_2008_TABLE_ENTITY points at
        /// (360), which the table's extension dictionary holds under ACAD_XREC_ROUNDTRIP; null where there is none.
        /// </summary>
        private DxfItem ContentItem()
        {
            DxfFile file = Item.File;
            DxfItem dictionary = file.ObjectItem(file.ExtensionDictionaryOf(Item));
            DxfItem record =
                dictionary == null || dictionary.Type != "DICTIONARY"
                    ? null
                    : file.ObjectItem(EntryOf(file.GroupsOf(dictionary), "ACAD_XREC_ROUNDTRIP"));

            if (record == null || record.Type != "XRECORD")
            {
                return null;
            }

            IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(record);

            for (int i = 0; i + 1 < groups.Count; i++)
            {
                if (groups[i].TypeCode == 102 && groups[i].Value.Trim() == "ACAD_ROUNDTRIP_2008_TABLE_ENTITY")
                {
                    DxfItem content = groups[i + 1].TypeCode == 360 ? file.ObjectItem(groups[i + 1].Value) : null;
                    return content != null && content.Type == "TABLECONTENT" ? content : null;
                }
            }

            return null;
        }

        /// <summary>The handle of the entry of a name of a dictionary's groups: the 350 or 360 after its 3; null where it has none.</summary>
        private static string EntryOf(IReadOnlyList<DxfTypedValue> groups, string name)
        {
            for (int i = 0; i + 1 < groups.Count; i++)
            {
                if (
                    groups[i].TypeCode == 3
                    && string.Equals(groups[i].Value, name, StringComparison.Ordinal)
                    && (groups[i + 1].TypeCode == 350 || groups[i + 1].TypeCode == 360)
                )
                {
                    return groups[i + 1].Value;
                }
            }

            return null;
        }

        /// <summary>
        /// Makes cells of the TABLECONTENT unlinked, as AutoCAD's <c>RemoveDataLink</c>: each one's 92 made even and the run of
        /// its link (340, 93, 94, 96) taken out, and the flag 4 of a linked cell cleared in the state of every cell of its range
        /// (<paramref name="flagged"/>, as <see cref="ContentLinks"/> reads them), in one writing of the record, every other
        /// group kept as it is. AutoCAD 2021 read a cell of the range left with its state 4, once the link was taken away, as
        /// linked with no range, and saved it so (its 73-n); a cell of the flag 4 outside the ranges is left as it is.
        /// </summary>
        private void TakeOutOfContent(List<LinkedRange> links, Dictionary<(int, int), int> flagged)
        {
            if (links.Count == 0)
            {
                return;
            }

            CheckEditable();
            DxfItem content = ContentItem();

            if (content == null)
            {
                return;
            }

            // Where the states of the flag 4 of the ranges' cells stand, their top left cells' among them, first to last.
            var states = new List<int>();

            foreach (KeyValuePair<(int, int), int> state in flagged)
            {
                if (links.Exists(l => l.Holds(state.Key.Item1, state.Key.Item2)))
                {
                    states.Add(state.Value);
                }
            }

            states.Sort();
            var cells = links.ConvertAll(l => l.Cell);
            cells.Sort((a, b) => b.LinkAt.CompareTo(a.LinkAt));
            ContentGroups(content, true, out ContentFlat flat);

            // Where the TABLECONTENT is kept with its cells, each one's own groups are changed and the record is written by
            // copying the bytes of the others, not by reading every group from the first cell changed and writing it again.
            if (flat != null && InOneCellEach(flat, states, cells))
            {
                _contentBytes = null;
                _scanned = null;

                foreach (int at in states)
                {
                    ContentGridCell own = flat.CellAt(at, out int start, out _);
                    int flags = int.Parse(
                        own.Groups[at - start].Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture
                    );
                    own.Groups[at - start] = new KeyValuePair<int, string>(
                        90,
                        (flags & ~4).ToString(CultureInfo.InvariantCulture)
                    );
                    own.Dirty = true;
                }

                foreach (ContentCell cell in cells)
                {
                    ContentGridCell own = flat.CellAt(cell.LinkAt, out int start, out _);
                    int at = cell.LinkAt - start;
                    int linked = int.TryParse(
                        own.Groups[at].Value.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int read
                    )
                        ? read
                        : 1;
                    own.Groups[at] = new KeyValuePair<int, string>(
                        92,
                        (linked & ~1).ToString(CultureInfo.InvariantCulture)
                    );
                    own.Groups.RemoveRange(at + 1, cell.Run);
                    own.Dirty = true;
                }

                WriteContent(content, flat.Kept);
                return;
            }

            int from =
                cells[cells.Count - 1].FlagAt >= 0 ? cells[cells.Count - 1].FlagAt : cells[cells.Count - 1].LinkAt;
            from = states.Count > 0 ? Math.Min(from, states[0]) : from;
            List<DxfTypedValue> tail = Item.File.TailOf(content, from);
            var groups = tail.ConvertAll(g => new KeyValuePair<int, string>(g.TypeCode, g.Value));

            // The states first, where they stand before any run is taken out.
            foreach (int at in states)
            {
                int flags = int.Parse(
                    groups[at - from].Value.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture
                );
                groups[at - from] = new KeyValuePair<int, string>(
                    90,
                    (flags & ~4).ToString(CultureInfo.InvariantCulture)
                );
            }

            foreach (ContentCell cell in cells)
            {
                int at = cell.LinkAt - from;
                int linked = int.TryParse(
                    groups[at].Value.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int read
                )
                    ? read
                    : 1;
                groups[at] = new KeyValuePair<int, string>(92, (linked & ~1).ToString(CultureInfo.InvariantCulture));
                groups.RemoveRange(at + 1, cell.Run);
            }

            Item.File.ReplaceTail(content, from, groups);
        }

        /// <summary>
        /// Whether every state given stands among the groups of a cell of a kept TABLECONTENT, and every run of a link (its 92 and
        /// the groups after it), so that each cell is changed by itself.
        /// </summary>
        private static bool InOneCellEach(ContentFlat flat, List<int> states, List<ContentCell> cells)
        {
            foreach (int at in states)
            {
                if (flat.CellAt(at, out _, out _) == null)
                {
                    return false;
                }
            }

            foreach (ContentCell cell in cells)
            {
                if (flat.CellAt(cell.LinkAt, out _, out int end) == null || cell.LinkAt + cell.Run >= end)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Reads the TABLECONTENT of the table, where it has one, to be kept with its cells (<see cref="ContentBytesOf"/>), for
        /// the links it names to be read from the cells and the record to be written by copying the bytes of those left as they
        /// are: asked by what links and unlinks, which read the groups once and write the cell.
        /// </summary>
        private void KeepContent()
        {
            if (IsResident)
            {
                HeldContent(ContentItem(), true);
            }
        }

        /// <summary>
        /// The groups of the TABLECONTENT as <see cref="DxfFile.GroupsOf"/> gives them, in the places they have there: taken from the
        /// grid kept (<paramref name="flat"/> is it, for the cells to be found by their places) where the TABLECONTENT is kept for
        /// the record as it stands, or, where <paramref name="read"/> asks, is read now to be kept; else read from the record
        /// (<paramref name="flat"/> null).
        /// </summary>
        private ContentSource ContentGroups(DxfItem content, bool read, out ContentFlat flat)
        {
            ContentBytes kept = HeldContent(content, read);
            flat = kept == null ? null : kept.Flat ?? (kept.Flat = new ContentFlat(kept));
            return flat != null ? flat : new GroupsSource(Item.File.GroupsOf(content));
        }

        /// <summary>
        /// Makes the tail of a TABLECONTENT, from the state of a cell, name a link as <see cref="SetDataLink(DxfCellRange, DxfDataLink)"/>
        /// puts one: the 92 at the place given made odd, its run, if any, made the link's (340, the rows 93, the columns 94 and
        /// a 96 of 1), and, where <paramref name="flagged"/> says the tail begins with the cell's state, its flag 4 set.
        /// </summary>
        private static void PutLink(
            List<KeyValuePair<int, string>> tail,
            int at,
            bool flagged,
            string handle,
            DxfCellRange range
        )
        {
            int linked = int.TryParse(
                tail[at].Value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int read
            )
                ? read
                : 0;
            int run = 0;

            foreach (int code in new[] { 340, 93, 94, 96 })
            {
                run += (linked & 1) != 0 && at + 1 + run < tail.Count && tail[at + 1 + run].Key == code ? 1 : 0;
            }

            tail[at] = new KeyValuePair<int, string>(92, (linked | 1).ToString(CultureInfo.InvariantCulture));
            tail.RemoveRange(at + 1, run);
            tail.InsertRange(
                at + 1,
                new[]
                {
                    new KeyValuePair<int, string>(340, handle),
                    new KeyValuePair<int, string>(
                        93,
                        (range.BottomRow - range.TopRow + 1).ToString(CultureInfo.InvariantCulture)
                    ),
                    new KeyValuePair<int, string>(
                        94,
                        (range.RightColumn - range.LeftColumn + 1).ToString(CultureInfo.InvariantCulture)
                    ),
                    new KeyValuePair<int, string>(96, "1"),
                }
            );

            if (
                flagged
                && int.TryParse(tail[0].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int flags)
            )
            {
                tail[0] = new KeyValuePair<int, string>(90, (flags | 4).ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Whether groups are those of a list from a place on, each of the same code and text.</summary>
        private static bool SameGroups(
            List<KeyValuePair<int, string>> groups,
            List<KeyValuePair<int, string>> list,
            int from
        )
        {
            if (list.Count - from != groups.Count)
            {
                return false;
            }

            for (int k = 0; k < groups.Count; k++)
            {
                if (
                    groups[k].Key != list[from + k].Key
                    || !string.Equals(groups[k].Value, list[from + k].Value, StringComparison.Ordinal)
                )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A cell of a TABLECONTENT that names a link: where its state (90) and its 92 stand among the record's groups, and the run of its link after the 92.</summary>
        private sealed class ContentCell
        {
            internal ContentCell(
                int row,
                int column,
                int flagAt,
                int linkAt,
                int run,
                string handle,
                long rows,
                long columns
            )
            {
                Row = row;
                Column = column;
                FlagAt = flagAt;
                LinkAt = linkAt;
                Run = run;
                Handle = handle;
                Rows = rows;
                Columns = columns;
            }

            internal int Row { get; }

            internal int Column { get; }

            internal int FlagAt { get; }

            internal int LinkAt { get; }

            internal int Run { get; }

            internal string Handle { get; }

            internal long Rows { get; }

            internal long Columns { get; }
        }

        #endregion

        #region The links of the cells

        /// <summary>
        /// The links the cells of a layout name, by their top left cells row by row: each a text cell whose first 92 before its
        /// value is odd and followed by a handle (340), its rows (93) and columns (94) after it, one where it gives none, the
        /// range cut at the table's last row and column; a block cell, and a cell past the table's rows, names none.
        /// </summary>
        private static List<LinkedRange> Links(Layout layout)
        {
            var links = new List<LinkedRange>();
            int columns = layout.Columns;

            for (int k = 0; columns > 0 && k < layout.CellStart.Count && k / columns < layout.Rows; k++)
            {
                int from = layout.CellStart[k];
                int to = k + 1 < layout.CellStart.Count ? layout.CellStart[k + 1] : layout.CellsEnd;
                LinkedRange link = LinkOf(layout.Groups.List, from, to, k / columns, k % columns, layout.Rows, columns);

                if (link != null)
                {
                    links.Add(link);
                }
            }

            return links;
        }

        /// <summary>
        /// The link a cell names, as <see cref="Links"/> reads it: the cell's groups are those of <paramref name="list"/> from
        /// <paramref name="from"/> to <paramref name="to"/>, the cell the one of the row and column given in a table of the rows
        /// and columns given; null where it names none.
        /// </summary>
        private static LinkedRange LinkOf(
            List<KeyValuePair<int, string>> list,
            int from,
            int to,
            int row,
            int column,
            int rows,
            int columns
        )
        {
            int at = IsTextCell(list, from) ? LinkFlagAt(list, from, to) : -1;

            if (at < 0 || LinkRun(list, at, to) == 0 || list[at + 1].Key != 340)
            {
                return null;
            }

            string handle = list[at + 1].Value.Trim();
            int next = at + 2;
            long high = 1;
            long wide = 1;

            if (next < to && list[next].Key == 93)
            {
                high = Count(list[next].Value);
                next++;
            }

            if (next < to && list[next].Key == 94)
            {
                wide = Count(list[next].Value);
            }

            return handle.Length > 0
                ? new LinkedRange(
                    row,
                    column,
                    (int)Math.Min(rows - 1, row + high - 1),
                    (int)Math.Min(columns - 1, column + wide - 1),
                    handle
                )
                : null;
        }

        /// <summary>The handles of the links a layout's cells name, each once, by their top left cells row by row.</summary>
        private static List<string> LinkHandles(Layout layout)
        {
            var handles = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (LinkedRange link in Links(layout))
            {
                if (seen.Add(link.Handle))
                {
                    handles.Add(link.Handle);
                }
            }

            return handles;
        }

        /// <summary>The link each cell is to name, by its index row by row: the first of those given whose top left cell it is; null for the rest.</summary>
        private static LinkedRange[] Anchors(int cells, int columns, IList<LinkedRange> links)
        {
            var anchored = new LinkedRange[cells];

            foreach (LinkedRange link in links)
            {
                long index = (long)link.TopRow * columns + link.LeftColumn;

                if (columns > 0 && link.LeftColumn < columns && index < cells && anchored[index] == null)
                {
                    anchored[index] = link;
                }
            }

            return anchored;
        }

        /// <summary>
        /// A cell's groups naming a link as asked: the link's handle, rows and columns (340, 93, 94) and a 96 of nought after
        /// its 92, made odd, put in after its turn where it has none; or, for null, the link's groups taken out and its 92 made
        /// even. The groups as they are where they name it so already, a link of no 96 among them.
        /// </summary>
        private static List<KeyValuePair<int, string>> Linked(List<KeyValuePair<int, string>> groups, LinkedRange link)
        {
            int at = LinkFlagAt(groups, 0, groups.Count);
            int run = at < 0 ? 0 : LinkRun(groups, at, groups.Count);

            if (link == null && run == 0)
            {
                return groups;
            }

            string rows =
                link == null ? null : (link.BottomRow - link.TopRow + 1).ToString(CultureInfo.InvariantCulture);
            string columns =
                link == null ? null : (link.RightColumn - link.LeftColumn + 1).ToString(CultureInfo.InvariantCulture);

            if (
                link != null
                && run >= 3
                && groups[at + 1].Key == 340
                && groups[at + 2].Key == 93
                && groups[at + 3].Key == 94
                && string.Equals(groups[at + 1].Value.Trim(), link.Handle, StringComparison.OrdinalIgnoreCase)
                && Count(groups[at + 2].Value) == link.BottomRow - link.TopRow + 1
                && Count(groups[at + 3].Value) == link.RightColumn - link.LeftColumn + 1
            )
            {
                return groups;
            }

            var made = new List<KeyValuePair<int, string>>(groups);
            made.RemoveRange(at < 0 ? 0 : at + 1, run);

            if (at < 0)
            {
                CellView view = View(made);
                view.SetHead(92, "0");
                made = view.Groups.List;
                at = LinkFlagAt(made, 0, made.Count);
            }

            int flags = int.TryParse(
                made[at].Value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int read
            )
                ? read
                : 0;
            made[at] = new KeyValuePair<int, string>(
                92,
                (link == null ? flags & ~1 : flags | 1).ToString(CultureInfo.InvariantCulture)
            );

            if (link != null)
            {
                made.InsertRange(
                    at + 1,
                    new[]
                    {
                        new KeyValuePair<int, string>(340, link.Handle),
                        new KeyValuePair<int, string>(93, rows),
                        new KeyValuePair<int, string>(94, columns),
                        new KeyValuePair<int, string>(96, "0"),
                    }
                );
            }

            return made;
        }

        /// <summary>Whether the cell whose 171 stands at a place is a text cell: its 171 of 1, the only kind of cell that names a link.</summary>
        private static bool IsTextCell(List<KeyValuePair<int, string>> list, int at) =>
            at < list.Count && list[at].Key == 171 && list[at].Value.Trim() == "1";

        /// <summary>Where a cell's first 92 stands, before its value (<c>301 CELL_VALUE</c>); -1 where it has none.</summary>
        private static int LinkFlagAt(List<KeyValuePair<int, string>> list, int from, int to)
        {
            for (int i = from + 1; i < to; i++)
            {
                int code = list[i].Key;

                if (code == 301 && list[i].Value.Trim() == "CELL_VALUE")
                {
                    return -1;
                }

                if (code == 92)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// How many groups of a link follow a cell's 92 where it is odd: a 340, a 93, a 94 and a 96, each where it stands in
        /// that order; nought for a 92 that is even or followed by none of them.
        /// </summary>
        private static int LinkRun(List<KeyValuePair<int, string>> list, int at, int to)
        {
            if (
                !int.TryParse(list[at].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int flags)
                || (flags & 1) == 0
            )
            {
                return 0;
            }

            int next = at + 1;

            foreach (int code in new[] { 340, 93, 94, 96 })
            {
                next += next < to && list[next].Key == code ? 1 : 0;
            }

            return next - at - 1;
        }

        /// <summary>A count of rows or columns of a link, one where it gives none above nought.</summary>
        private static long Count(string text) =>
            long.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long count)
            && count >= 1
                ? count
                : 1;

        /// <summary>The links as rows (or columns) are put in at a place: one they go above or left of moves with its cells, one they go into grows by them, as a block of merged cells does.</summary>
        private static List<LinkedRange> LinksInserted(Layout layout, bool rowsOf, int at, int count)
        {
            var links = new List<LinkedRange>();

            foreach (LinkedRange link in Links(layout))
            {
                int first = rowsOf ? link.TopRow : link.LeftColumn;
                int last = rowsOf ? link.BottomRow : link.RightColumn;
                int newFirst = at <= first ? first + count : first;
                int newLast = at <= last ? last + count : last;
                links.Add(
                    rowsOf
                        ? link.With(newFirst, link.LeftColumn, newLast, link.RightColumn)
                        : link.With(link.TopRow, newFirst, link.BottomRow, newLast)
                );
            }

            return links;
        }

        /// <summary>The links as rows (or columns) are taken out from a place: each shrunk to what is left of it, and gone where nothing is, as a block of merged cells is.</summary>
        private static List<LinkedRange> LinksDeleted(Layout layout, bool rowsOf, int at, int count)
        {
            var links = new List<LinkedRange>();

            foreach (LinkedRange link in Links(layout))
            {
                int first = rowsOf ? link.TopRow : link.LeftColumn;
                int last = rowsOf ? link.BottomRow : link.RightColumn;
                int newFirst =
                    first < at ? first
                    : first >= at + count ? first - count
                    : at;
                int newLast =
                    last < at ? last
                    : last >= at + count ? last - count
                    : at - 1;

                if (newLast >= newFirst)
                {
                    links.Add(
                        rowsOf
                            ? link.With(newFirst, link.LeftColumn, newLast, link.RightColumn)
                            : link.With(link.TopRow, newFirst, link.BottomRow, newLast)
                    );
                }
            }

            return links;
        }

        /// <summary>The links of a table given a size: each cut at its last row and column, and gone where its top left cell is past them.</summary>
        private static List<LinkedRange> LinksCut(Layout layout, int rows, int columns)
        {
            var links = new List<LinkedRange>();

            foreach (LinkedRange link in Links(layout))
            {
                if (link.TopRow < rows && link.LeftColumn < columns)
                {
                    links.Add(
                        link.With(
                            link.TopRow,
                            link.LeftColumn,
                            Math.Min(link.BottomRow, rows - 1),
                            Math.Min(link.RightColumn, columns - 1)
                        )
                    );
                }
            }

            return links;
        }

        /// <summary>A range of cells linked to the DATALINK of a handle, by a cell of the TABLECONTENT or of the table's own.</summary>
        private sealed class LinkedRange
        {
            internal LinkedRange(
                int topRow,
                int leftColumn,
                int bottomRow,
                int rightColumn,
                string handle,
                ContentCell cell = null
            )
            {
                TopRow = topRow;
                LeftColumn = leftColumn;
                BottomRow = bottomRow;
                RightColumn = rightColumn;
                Handle = handle;
                Cell = cell;
            }

            internal int TopRow { get; }

            internal int LeftColumn { get; }

            internal int BottomRow { get; }

            internal int RightColumn { get; }

            internal string Handle { get; }

            /// <summary>The cell of the TABLECONTENT that names the link; null for a link a cell of the table's own names.</summary>
            internal ContentCell Cell { get; }

            internal DxfCellRange Range => new DxfCellRange(TopRow, LeftColumn, BottomRow, RightColumn);

            internal bool Holds(int row, int column) =>
                row >= TopRow && row <= BottomRow && column >= LeftColumn && column <= RightColumn;

            internal LinkedRange With(int topRow, int leftColumn, int bottomRow, int rightColumn) =>
                new LinkedRange(topRow, leftColumn, bottomRow, rightColumn, Handle);
        }

        #endregion
    }
}
