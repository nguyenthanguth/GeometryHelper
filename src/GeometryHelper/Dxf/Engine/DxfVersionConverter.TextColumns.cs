using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfVersionConverter
    {
        #region Columns going down

        private Dictionary<Record, List<string>> _joinedColumnTexts;
        private Dictionary<Record, double> _joinedMaxActualHeight;

        /// <summary>
        /// Converts R2018 multi-column MTEXT entities (embedded object <c>101</c>) to the pre-R2018 form
        /// (<c>ACAD_MTEXT_COLUMN_INFO_BEGIN</c>, single-column group <c>41</c>, optional sibling MTEXT entities linked by
        /// <c>ACAD_MTEXT_COLUMNS_BEGIN</c>, and <c>ACAD_MTEXT_DEFINED_HEIGHT_BEGIN</c> plus <c>ACDB_RECOMPOSE_DATA</c>
        /// below R2007), and preserves positive group <c>46</c> in <c>ACAD_MTEXT_DEFINED_HEIGHT_BEGIN</c> for any MTEXT
        /// saved below R2007. Content splitting across columns counts paragraphs, not wrapped lines, so it is approximate;
        /// AutoCAD reflows the text on open.
        /// </summary>
        private void SplitColumns()
        {
            List<string> recompose = _target < 1021 ? new List<string>() : null;

            foreach (string name in new[] { "BLOCKS", "ENTITIES" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                var rebuilt = new List<Record>(section.Records.Count);
                var pending = new List<Record>();

                foreach (Record record in section.Records)
                {
                    if (record.Type == "ENDBLK" && pending.Count > 0)
                    {
                        rebuilt.AddRange(pending);
                        pending.Clear();
                    }

                    rebuilt.Add(record);

                    if (!record.Dropped && record.Type == "MTEXT")
                    {
                        ColumnsDown(record, pending, recompose);
                    }
                }

                if (pending.Count > 0)
                {
                    rebuilt.AddRange(pending);
                }

                if (rebuilt.Count != section.Records.Count)
                {
                    section.Records.Clear();
                    section.Records.AddRange(rebuilt);
                }
            }

            if (recompose != null && recompose.Count > 0)
            {
                ListMTextsForRecompose(recompose);
            }
        }

        /// <summary>
        /// Gives one MTEXT of R2018 in columns its pre-R2018 form and appends any overflow column siblings to
        /// <paramref name="siblings"/>; for any MTEXT without an embedded object going below R2007, moves a positive
        /// group <c>46</c> to <c>ACAD_MTEXT_DEFINED_HEIGHT</c> extended data before <see cref="Trim"/> removes group
        /// <c>46</c>. When <paramref name="recompose"/> is non-null, records the primary handle of every MTEXT that
        /// carries <c>ACAD_MTEXT_COLUMN_INFO</c> for <c>ACDB_RECOMPOSE_DATA</c>.
        /// </summary>
        private void ColumnsDown(Record record, List<Record> siblings, List<string> recompose)
        {
            List<Group> groups = record.Groups;

            if (!Subclass(groups, "AcDbMText", out int start, out int end))
            {
                return;
            }

            int embedded = groups.FindIndex(start, end - start, g => g.Code == 101);

            if (embedded < 0)
            {
                if (_target < 1021)
                {
                    if (!HasAcadBlock(groups, "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"))
                    {
                        int hAt = groups.FindIndex(start, end - start, g => g.Code == 46);

                        if (hAt >= 0 && Numbers.TryRead(groups[hAt].Value, out double hVal) && hVal > 0.0)
                        {
                            AppendAcadXData(groups, BuildDefinedHeightXData(groups[hAt].Value));
                        }
                    }

                    if (
                        recompose != null
                        && HasAcadBlock(groups, "ACAD_MTEXT_COLUMN_INFO_BEGIN")
                        && HandleOf(record) is string existingHandle
                    )
                    {
                        recompose.Add(existingHandle);
                    }
                }

                return;
            }

            string type = "2";
            string count = "1";
            string width = "0.0";
            bool hasWidth = false;
            string gutter = "0.0";
            string auto = "0";
            string reversed = "0";
            string embDefined = null;
            string embTotal = null;
            var heights = new List<string>();

            for (int i = embedded + 1; i < end; i++)
            {
                switch (groups[i].Code)
                {
                    case 71:
                        type = groups[i].Value.Trim();
                        break;
                    case 72:
                        count = groups[i].Value.Trim();
                        break;
                    case 44:
                        width = groups[i].Value;
                        hasWidth = true;
                        break;
                    case 45:
                        gutter = groups[i].Value;
                        break;
                    case 73:
                        auto = groups[i].Value.Trim();
                        break;
                    case 74:
                        reversed = groups[i].Value.Trim();
                        break;
                    case 41:
                        embDefined = groups[i].Value;
                        break;
                    case 42:
                        embTotal = groups[i].Value;
                        break;
                    case 46:
                        heights.Add(groups[i].Value);
                        break;
                }
            }

            Numbers.TryRead(width, out double colWidth);
            Numbers.TryRead(gutter, out double colGutter);
            Number(count, out int colCount);

            if (colCount <= 0)
            {
                if (heights.Count > 0)
                {
                    colCount = heights.Count;
                }
                else
                {
                    string spanText = embTotal ?? ValueOf(groups, start, embedded, 41, "0.0");
                    double each = Math.Abs(colWidth + colGutter);
                    colCount =
                        Numbers.TryRead(spanText, out double spanVal) && spanVal > 0.0 && each > 1E-6
                            ? Math.Max(1, (int)Math.Round((spanVal + colGutter) / each, MidpointRounding.ToEven))
                            : 1;
                }
            }

            bool isStatic = type == "1";
            bool isManual = type == "2" && auto == "0";
            bool isReversed = reversed != "0";

            int outerHeightAt = groups.FindIndex(start, embedded - start, g => g.Code == 46);
            string primaryHeightStr = "0.0";

            if (isManual && heights.Count > 0)
            {
                primaryHeightStr = heights[0];
            }
            else if (
                outerHeightAt >= 0
                && Numbers.TryRead(groups[outerHeightAt].Value, out double outerH)
                && outerH > 0.0
            )
            {
                primaryHeightStr = groups[outerHeightAt].Value;
            }
            else if (embDefined != null && Numbers.TryRead(embDefined, out double embH) && embH > 0.0)
            {
                primaryHeightStr = embDefined;
            }

            Numbers.TryRead(primaryHeightStr, out double primaryHeightVal);

            // Group 41 holds the width of one column before R2018 (AutoCAD 2021 R2000..R2013).
            if (hasWidth)
            {
                int refWidthAt = groups.FindIndex(start, embedded - start, g => g.Code == 41);

                if (refWidthAt >= 0)
                {
                    groups[refWidthAt] = new Group(41, width);
                }
            }

            // For manual dynamic columns going to R2007..R2013, outer group 46 holds the first column's height.
            if (isManual && heights.Count > 0 && _target >= 1021)
            {
                if (outerHeightAt >= 0)
                {
                    groups[outerHeightAt] = new Group(46, heights[0]);
                }
                else
                {
                    int refWidthAt = groups.FindIndex(start, embedded - start, g => g.Code == 41);

                    if (refWidthAt >= 0)
                    {
                        groups.Insert(refWidthAt + 1, new Group(46, heights[0]));
                        embedded++;
                        end++;
                    }
                }
            }

            double textHeight =
                Numbers.TryRead(ValueOf(groups, start, embedded, 40, "2.5"), out double th) && th > 0.0 ? th : 2.5;
            double spacingFactor =
                Numbers.TryRead(ValueOf(groups, start, embedded, 44, "1.0"), out double sf) && sf > 0.0 ? sf : 1.0;

            var manualHeightVals = new List<double>(heights.Count);

            foreach (string hText in heights)
            {
                manualHeightVals.Add(Numbers.TryRead(hText, out double hv) ? hv : 0.0);
            }

            string fullText = TextOf(record);
            List<string> chunks =
                colCount > 1
                    ? SplitColumnContents(
                        fullText,
                        isStatic,
                        isManual,
                        colCount,
                        primaryHeightVal,
                        manualHeightVals,
                        textHeight,
                        spacingFactor
                    )
                    : new List<string> { fullText };

            // Keep column count (76) consistent with the dynamic columns actually written (47); never 76=5 with 47=2.
            if (!isStatic && !isManual)
            {
                colCount = chunks.Count;
            }
            else if (isManual && chunks.Count > 1)
            {
                colCount = chunks.Count;

                while (heights.Count < colCount)
                {
                    heights.Add("0.0");
                }

                if (heights.Count > colCount)
                {
                    heights.RemoveRange(colCount, heights.Count - colCount);
                }
            }

            groups.RemoveRange(embedded, end - embedded);

            var info = new List<Group>
            {
                new Group(1000, "ACAD_MTEXT_COLUMN_INFO_BEGIN"),
                Whole(1070, 75),
                new Group(1070, type.PadLeft(_padded ? 6 : 0)),
                Whole(1070, 79),
                new Group(1070, auto.PadLeft(_padded ? 6 : 0)),
                Whole(1070, 76),
                Whole(1070, colCount),
                Whole(1070, 78),
                new Group(1070, reversed.PadLeft(_padded ? 6 : 0)),
                Whole(1070, 48),
                new Group(1040, width),
                Whole(1070, 49),
                new Group(1040, gutter),
            };

            if (heights.Count > 0)
            {
                info.Add(Whole(1070, 50));
                info.Add(Whole(1070, heights.Count));

                foreach (string height in heights)
                {
                    info.Add(new Group(1040, height));
                }
            }

            info.Add(new Group(1000, "ACAD_MTEXT_COLUMN_INFO_END"));

            var extraXData = new List<Group>(info);

            if (chunks.Count > 1 && Subclass(groups, "AcDbMText", out int bodyStart, out int bodyEnd))
            {
                int attachment = Whole(ValueOf(groups, bodyStart, bodyEnd, 71, "1"), 1);
                GeoVector3 dir = MTextDirection(groups, bodyStart, bodyEnd);
                List<Group> templateGroups = ExtractSiblingTemplate(groups);
                var siblingHandles = new List<string>(chunks.Count - 1);

                for (int k = 1; k < chunks.Count; k++)
                {
                    string handle = NewHandle() ?? HandleAfterTheLast();
                    siblingHandles.Add(handle);
                }

                double shift0 = ColumnOffset(0, chunks.Count, attachment, isReversed, colWidth, colGutter);

                if (Math.Abs(shift0) > 1E-12)
                {
                    ShiftMTextLocation(groups, bodyStart, bodyEnd, dir.Multiply(shift0));
                }

                SetText(record, chunks[0]);

                extraXData.Add(new Group(1000, "ACAD_MTEXT_COLUMNS_BEGIN"));
                extraXData.Add(Whole(1070, 47));
                extraXData.Add(Whole(1070, chunks.Count));

                for (int k = 1; k < chunks.Count; k++)
                {
                    extraXData.Add(new Group(1005, siblingHandles[k - 1]));

                    string sibHeightStr = isManual ? (k < heights.Count ? heights[k] : "0.0") : primaryHeightStr;
                    double shiftK = ColumnOffset(k, chunks.Count, attachment, isReversed, colWidth, colGutter);
                    siblings.Add(
                        MakeColumnSibling(
                            templateGroups,
                            siblingHandles[k - 1],
                            chunks[k],
                            dir.Multiply(shiftK),
                            sibHeightStr,
                            info
                        )
                    );
                }

                extraXData.Add(new Group(1000, "ACAD_MTEXT_COLUMNS_END"));
            }
            else if (isStatic && _target < 1021)
            {
                // Keep ACAD_MTEXT_COLUMNS on an unsplit static column set below R2007 so GH's reader preserves StaticColumns.
                extraXData.Add(new Group(1000, "ACAD_MTEXT_COLUMNS_BEGIN"));
                extraXData.Add(Whole(1070, 47));
                extraXData.Add(Whole(1070, 1));
                extraXData.Add(new Group(1000, "ACAD_MTEXT_COLUMNS_END"));
            }

            if (_target < 1021 && primaryHeightVal > 0.0 && !HasAcadBlock(groups, "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"))
            {
                extraXData.AddRange(BuildDefinedHeightXData(primaryHeightStr));
            }

            AppendAcadXData(groups, extraXData);

            if (recompose != null && HandleOf(record) is string primaryHandle)
            {
                recompose.Add(primaryHandle);
            }
        }

        /// <summary>
        /// Lists primary column MTEXT handles in the root dictionary's <c>ACDB_RECOMPOSE_DATA</c> XRECORD (group
        /// <c>330</c>, ordered by <see cref="DxfTable.CompareHandles"/>), creating the XRECORD where absent, so AutoCAD
        /// 2021 recomposes columns when opening a pre-R2007 DXF.
        /// </summary>
        private void ListMTextsForRecompose(List<string> wanted)
        {
            Section objects = Find("OBJECTS");

            if (objects == null)
            {
                return;
            }

            Record root = objects.Records.Find(r => !r.Dropped && r.Type == "DICTIONARY" && OwnerOf(r) == "0");

            if (root == null)
            {
                return;
            }

            string existingHandle = null;

            for (int i = 1; i + 1 < root.Groups.Count; i++)
            {
                if (
                    root.Groups[i].Code == 3
                    && string.Equals(root.Groups[i].Value.Trim(), "ACDB_RECOMPOSE_DATA", StringComparison.Ordinal)
                    && (root.Groups[i + 1].Code == 350 || root.Groups[i + 1].Code == 360)
                )
                {
                    existingHandle = root.Groups[i + 1].Value.Trim();
                    break;
                }
            }

            Record xrecord =
                existingHandle == null
                    ? null
                    : objects.Records.Find(r =>
                        !r.Dropped
                        && r.Type == "XRECORD"
                        && string.Equals(HandleOf(r), existingHandle, StringComparison.OrdinalIgnoreCase)
                    )
                        ?? _added.Find(r =>
                            !r.Dropped
                            && r.Type == "XRECORD"
                            && string.Equals(HandleOf(r), existingHandle, StringComparison.OrdinalIgnoreCase)
                        );

            if (xrecord != null)
            {
                MergeRecomposeHandles(xrecord, wanted);
                return;
            }

            var listed = new List<string>();
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string handle in wanted)
            {
                if (have.Add(handle))
                {
                    listed.Add(handle);
                }
            }

            if (listed.Count == 0)
            {
                return;
            }

            listed.Sort(DxfTable.CompareHandles);
            string rootHandle = HandleOf(root);
            string newHandle = NewHandle() ?? HandleAfterTheLast();

            if (rootHandle == null || newHandle == null)
            {
                return;
            }

            int insertAt = root.Groups.FindIndex(g => g.Code == 1001);

            if (insertAt < 0)
            {
                insertAt = root.Groups.Count;
            }

            root.Groups.InsertRange(insertAt, new[] { new Group(3, "ACDB_RECOMPOSE_DATA"), new Group(350, newHandle) });

            var groups = new List<Group>(9 + listed.Count)
            {
                new Group(0, "XRECORD"),
                new Group(5, newHandle),
                new Group(102, "{ACAD_REACTORS"),
                new Group(330, rootHandle),
                new Group(102, "}"),
                new Group(330, rootHandle),
                new Group(100, "AcDbXrecord"),
                Whole(280, 1),
                Whole(90, 1),
            };

            foreach (string handle in listed)
            {
                groups.Add(new Group(330, handle));
            }

            _added.Add(new Record { Groups = groups });
        }

        /// <summary>Merges <paramref name="wanted"/> into an existing <c>ACDB_RECOMPOSE_DATA</c> XRECORD's <c>330</c> list.</summary>
        private void MergeRecomposeHandles(Record xrecord, List<string> wanted)
        {
            List<Group> groups = xrecord.Groups;

            if (!Subclass(groups, "AcDbXrecord", out int start, out int end))
            {
                return;
            }

            int at = groups.FindIndex(start + 1, end - start - 1, g => g.Code == 90);

            if (at < 0)
            {
                groups.Insert(end, Whole(90, 1));
                at = end;
                end++;
            }

            var listed = new List<string>();
            int runStart = at + 1;
            int runEnd = runStart;

            while (runEnd < end && groups[runEnd].Code == 330)
            {
                listed.Add(groups[runEnd].Value.Trim());
                runEnd++;
            }

            int before = listed.Count;
            var have = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);

            foreach (string handle in wanted)
            {
                if (have.Add(handle))
                {
                    listed.Add(handle);
                }
            }

            if (listed.Count == before)
            {
                return;
            }

            listed.Sort(DxfTable.CompareHandles);
            var replacement = new List<Group>(listed.Count);

            foreach (string handle in listed)
            {
                replacement.Add(new Group(330, handle));
            }

            groups.RemoveRange(runStart, runEnd - runStart);
            groups.InsertRange(runStart, replacement);
        }

        /// <summary>
        /// Splits an MTEXT's contents across columns so that concatenating the returned chunks reproduces
        /// <paramref name="text"/> verbatim: explicit <c>\N</c> column breaks first, else paragraph (<c>\P</c>/<c>^J</c>)
        /// overflow against each column's height. Paragraph counting does not measure line wrapping, so the split is
        /// approximate and AutoCAD reflows the text on open.
        /// </summary>
        private static List<string> SplitColumnContents(
            string text,
            bool isStatic,
            bool isManual,
            int colCount,
            double colHeight,
            List<double> manualHeights,
            double textHeight,
            double lineSpacingFactor
        )
        {
            if (string.IsNullOrEmpty(text))
            {
                return new List<string> { text ?? string.Empty };
            }

            List<string> explicitBreaks = SplitOnExplicitColumnBreaks(text);

            if (explicitBreaks.Count > 1)
            {
                if (isStatic && explicitBreaks.Count > colCount)
                {
                    var merged = new StringBuilder();

                    for (int i = colCount - 1; i < explicitBreaks.Count; i++)
                    {
                        merged.Append(explicitBreaks[i]);
                    }

                    explicitBreaks.RemoveRange(colCount - 1, explicitBreaks.Count - (colCount - 1));
                    explicitBreaks.Add(merged.ToString());
                }

                return explicitBreaks;
            }

            List<string> paragraphs = SplitParagraphs(text);

            if (paragraphs.Count <= 1)
            {
                return new List<string> { text };
            }

            double lineStep = textHeight * (5.0 / 3.0) * lineSpacingFactor;
            var chunks = new List<string>();
            int p = 0;
            int col = 0;

            while (p < paragraphs.Count)
            {
                double h = isManual ? (col < manualHeights.Count ? manualHeights[col] : 0.0) : colHeight;

                if (!(h > 0.0) || (isStatic && col == colCount - 1))
                {
                    var rest = new StringBuilder();

                    for (; p < paragraphs.Count; p++)
                    {
                        rest.Append(paragraphs[p]);
                    }

                    chunks.Add(rest.ToString());
                    break;
                }

                var sb = new StringBuilder();
                sb.Append(paragraphs[p++]);
                int lines = 1;

                while (p < paragraphs.Count && textHeight + lines * lineStep <= h + 1E-6)
                {
                    sb.Append(paragraphs[p++]);
                    lines++;
                }

                chunks.Add(sb.ToString());
                col++;
            }

            return chunks;
        }

        /// <summary>Splits <paramref name="text"/> after each unescaped <c>\N</c>, keeping <c>\N</c> at the end of its chunk.</summary>
        private static List<string> SplitOnExplicitColumnBreaks(string text)
        {
            var pieces = new List<string>();
            int start = 0;
            int backslashes = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == 'N' && (backslashes & 1) == 1 && i + 1 < text.Length)
                {
                    pieces.Add(text.Substring(start, i - start + 1));
                    start = i + 1;
                }

                backslashes = 0;
            }

            if (start < text.Length)
            {
                pieces.Add(text.Substring(start));
            }

            return pieces;
        }

        /// <summary>Splits <paramref name="text"/> after each unescaped <c>\P</c> or <c>^J</c> that is followed by more text.</summary>
        private static List<string> SplitParagraphs(string text)
        {
            var paragraphs = new List<string>();
            int start = 0;
            int backslashes = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                bool isBreak =
                    (c == 'P' && (backslashes & 1) == 1)
                    || (c == 'J' && i > 0 && text[i - 1] == '^' && backslashes == 0);

                if (isBreak && i + 1 < text.Length)
                {
                    paragraphs.Add(text.Substring(start, i - start + 1));
                    start = i + 1;
                }

                backslashes = 0;
            }

            if (start < text.Length)
            {
                paragraphs.Add(text.Substring(start));
            }

            return paragraphs;
        }

        /// <summary>Extracts a clean copy of the entity and MTEXT body groups (no XData and no header 102 blocks) for cloning sibling column MTEXTs.</summary>
        private static List<Group> ExtractSiblingTemplate(List<Group> groups)
        {
            var copy = new List<Group>(groups.Count);
            bool seenSubclass = false;
            bool inHeaderBlock = false;

            for (int i = 0; i < groups.Count; i++)
            {
                Group g = groups[i];

                if (g.Code == 1001)
                {
                    break;
                }

                if (g.Code == 100)
                {
                    seenSubclass = true;
                }

                if (!seenSubclass && g.Code == 102)
                {
                    inHeaderBlock = g.Value.StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (!seenSubclass && inHeaderBlock)
                {
                    continue;
                }

                copy.Add(g);
            }

            return copy;
        }

        /// <summary>Creates one sibling column MTEXT record from <paramref name="templateGroups"/> at <paramref name="offset"/>.</summary>
        private Record MakeColumnSibling(
            List<Group> templateGroups,
            string handle,
            string chunkText,
            GeoVector3 offset,
            string heightStr,
            List<Group> columnInfo
        )
        {
            var groups = new List<Group>(templateGroups.Count + columnInfo.Count + 8);
            groups.AddRange(templateGroups);

            for (int i = 1; i < groups.Count; i++)
            {
                if (groups[i].Code == 100)
                {
                    break;
                }

                if (groups[i].Code == 5)
                {
                    groups[i] = new Group(5, handle);
                    break;
                }
            }

            if (Subclass(groups, "AcDbMText", out int start, out int end))
            {
                if (offset.Length > 1E-12)
                {
                    ShiftMTextLocation(groups, start, end, offset);
                }

                int hAt = groups.FindIndex(start, end - start, g => g.Code == 46);

                if (hAt >= 0)
                {
                    groups[hAt] = new Group(46, heightStr);
                }
                else if (_target >= 1021)
                {
                    int wAt = groups.FindIndex(start, end - start, g => g.Code == 41);

                    if (wAt >= 0)
                    {
                        groups.Insert(wAt + 1, new Group(46, heightStr));
                    }
                }
            }

            var sibling = new Record { Groups = groups };
            SetText(sibling, chunkText);

            var xdata = new List<Group>(columnInfo);

            if (_target < 1021 && Numbers.TryRead(heightStr, out double hVal) && hVal > 0.0)
            {
                xdata.AddRange(BuildDefinedHeightXData(heightStr));
            }

            AppendAcadXData(groups, xdata);
            return sibling;
        }

        /// <summary>Builds the pre-R2007 <c>ACAD_MTEXT_DEFINED_HEIGHT_BEGIN</c>..END extended data block.</summary>
        private List<Group> BuildDefinedHeightXData(string heightStr) =>
            new List<Group>
            {
                new Group(1000, "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN"),
                Whole(1070, 46),
                new Group(1040, heightStr),
                new Group(1000, "ACAD_MTEXT_DEFINED_HEIGHT_END"),
            };

        /// <summary>Whether the record's extended data already contains a <c>1000</c> marker with value <paramref name="marker"/>.</summary>
        private static bool HasAcadBlock(List<Group> groups, string marker) =>
            groups.Exists(g => g.Code == 1000 && g.Value == marker);

        /// <summary>
        /// Reads and removes <c>ACAD_MTEXT_DEFINED_HEIGHT_BEGIN</c>..END from <paramref name="groups"/> (dropping an
        /// <c>ACAD</c> application left empty); returns the height string or null if absent.
        /// </summary>
        private static string TakeDefinedHeightXData(List<Group> groups)
        {
            int begin = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_DEFINED_HEIGHT_BEGIN");

            if (begin < 0)
            {
                return null;
            }

            int end = groups.FindIndex(begin, g => g.Code == 1000 && g.Value == "ACAD_MTEXT_DEFINED_HEIGHT_END");

            if (end < 0)
            {
                return null;
            }

            string defined = null;

            for (int i = begin + 1; i + 1 < end; i++)
            {
                if (groups[i].Code == 1070 && groups[i].Value.Trim() == "46" && groups[i + 1].Code == 1040)
                {
                    defined = groups[i + 1].Value;
                    break;
                }
            }

            groups.RemoveRange(begin, end - begin + 1);
            RemoveEmptyAcadApp(groups);
            return defined;
        }

        /// <summary>Removes an <c>1001 ACAD</c> extended data header if no data groups remain under it.</summary>
        private static void RemoveEmptyAcadApp(List<Group> groups)
        {
            int app = groups.FindIndex(g =>
                g.Code == 1001 && string.Equals(g.Value.Trim(), "ACAD", StringComparison.OrdinalIgnoreCase)
            );

            if (app >= 0)
            {
                int next = groups.FindIndex(app + 1, g => g.Code == 1001);

                if ((next < 0 ? groups.Count : next) == app + 1)
                {
                    groups.RemoveAt(app);
                }
            }
        }

        /// <summary>
        /// Computes the signed offset along the MTEXT direction for column <paramref name="columnIndex"/> (0-based) of
        /// <paramref name="columnCount"/> columns relative to the R2018 anchor point.
        /// </summary>
        private static double ColumnOffset(
            int columnIndex,
            int columnCount,
            int attachment,
            bool reversed,
            double columnWidth,
            double gutter
        )
        {
            int hAlign = attachment >= 1 && attachment <= 9 ? (attachment - 1) % 3 : 0;
            int slot = reversed ? columnCount - 1 - columnIndex : columnIndex;
            return (slot - hAlign * 0.5 * (columnCount - 1)) * (columnWidth + gutter);
        }

        /// <summary>Unit direction vector of an MTEXT from its groups <c>11/21/31</c>, else angle <c>50</c> in its normal's plane, else world X.</summary>
        private static GeoVector3 MTextDirection(List<Group> groups, int start, int stop)
        {
            if (groups.FindIndex(start, stop - start, g => g.Code == 11 || g.Code == 21 || g.Code == 31) >= 0)
            {
                double dx = Numbers.TryRead(ValueOf(groups, start, stop, 11, "1.0"), out double vx) ? vx : 1.0;
                double dy = Numbers.TryRead(ValueOf(groups, start, stop, 21, "0.0"), out double vy) ? vy : 0.0;
                double dz = Numbers.TryRead(ValueOf(groups, start, stop, 31, "0.0"), out double vz) ? vz : 0.0;
                var dir = new GeoVector3(dx, dy, dz);
                return dir.Length > 1E-12 ? dir.Divide(dir.Length) : new GeoVector3(1.0, 0.0, 0.0);
            }

            if (
                groups.FindIndex(start, stop - start, g => g.Code == 50) is int rotAt
                && rotAt >= 0
                && Numbers.TryRead(groups[rotAt].Value, out double degrees)
            )
            {
                double nx = Numbers.TryRead(ValueOf(groups, start, stop, 210, "0.0"), out double gx) ? gx : 0.0;
                double ny = Numbers.TryRead(ValueOf(groups, start, stop, 220, "0.0"), out double gy) ? gy : 0.0;
                double nz = Numbers.TryRead(ValueOf(groups, start, stop, 230, "1.0"), out double gz) ? gz : 1.0;
                var normal = new GeoVector3(nx, ny, nz);

                if (normal.Length <= 1E-12)
                {
                    normal = new GeoVector3(0.0, 0.0, 1.0);
                }

                double radians = degrees * (Math.PI / 180.0);
                return new DxfOcsTransform.Axes(normal).ToWorld(
                    new GeoVector3(Math.Cos(radians), Math.Sin(radians), 0.0)
                );
            }

            return new GeoVector3(1.0, 0.0, 0.0);
        }

        /// <summary>Formats a real value in DXF style (exact round-trip digits via <see cref="Numbers.Exact"/>, with <c>.0</c> on whole numbers).</summary>
        private static string FormatReal(double value)
        {
            string text = Numbers.Exact(value + 0.0);
            return text.IndexOf('.') < 0 && text.IndexOf('E') < 0 && text.IndexOf('e') < 0 ? text + ".0" : text;
        }

        /// <summary>Translates an MTEXT's insertion point (<c>10/20/30</c>) by <paramref name="delta"/>, leaving unchanged axes untouched.</summary>
        private static void ShiftMTextLocation(List<Group> groups, int start, int stop, GeoVector3 delta)
        {
            if (Math.Abs(delta.X) > 1E-12)
            {
                int xAt = groups.FindIndex(start, stop - start, g => g.Code == 10);

                if (xAt >= 0 && Numbers.TryRead(groups[xAt].Value, out double x))
                {
                    groups[xAt] = new Group(10, FormatReal(x + delta.X));
                }
            }

            if (Math.Abs(delta.Y) > 1E-12)
            {
                int yAt = groups.FindIndex(start, stop - start, g => g.Code == 20);

                if (yAt >= 0 && Numbers.TryRead(groups[yAt].Value, out double y))
                {
                    groups[yAt] = new Group(20, FormatReal(y + delta.Y));
                }
            }

            if (Math.Abs(delta.Z) > 1E-12)
            {
                int zAt = groups.FindIndex(start, stop - start, g => g.Code == 30);

                if (zAt >= 0 && Numbers.TryRead(groups[zAt].Value, out double z))
                {
                    groups[zAt] = new Group(30, FormatReal(z + delta.Z));
                }
            }
        }

        #endregion

        #region Columns going up

        /// <summary>
        /// Joins the MTEXTs of the columns of an MTEXT that is in columns by the extended data of ACAD, the form of R2013 and
        /// before, into the one MTEXT of R2018: the first column holds the handles of the MTEXTs of the later columns
        /// (<c>ACAD_MTEXT_COLUMNS_BEGIN</c>, 1005), each a text of its own that goes into the text of the first, at the end of it,
        /// as they stand (each column keeps the space it ended at: "One two " and "three four"), and out of the drawing
        /// (not told: AutoCAD makes them one text too). The list of handles goes with them.
        /// </summary>
        private void JoinColumns()
        {
            Dictionary<string, Record> texts = null;

            foreach (string name in new[] { "BLOCKS", "ENTITIES" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    if (record.Dropped || record.Type != "MTEXT")
                    {
                        continue;
                    }

                    int begin = record.Groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMNS_BEGIN");

                    if (begin < 0)
                    {
                        continue;
                    }

                    int end = record.Groups.FindIndex(begin, g =>
                        g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMNS_END"
                    );

                    if (end < 0)
                    {
                        continue;
                    }

                    if (texts == null)
                    {
                        texts = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

                        foreach (string held in new[] { "BLOCKS", "ENTITIES" })
                        {
                            foreach (Record one in Find(held)?.Records ?? new List<Record>())
                            {
                                string handle = one.Type == "MTEXT" ? HandleOf(one) : null;

                                if (handle != null)
                                {
                                    texts[handle] = one;
                                }
                            }
                        }
                    }

                    string firstText = TextOf(record);
                    var joined = new StringBuilder(firstText);
                    var colTexts = new List<string> { firstText };
                    double maxActualHeight = ExistingActualHeight(record);
                    int joinedCount = 1;

                    for (int i = begin + 1; i < end; i++)
                    {
                        if (
                            record.Groups[i].Code == 1005
                            && texts.TryGetValue(record.Groups[i].Value.Trim(), out Record column)
                            && column != record
                            && !column.Dropped
                        )
                        {
                            string colText = TextOf(column);
                            joined.Append(colText);
                            colTexts.Add(colText);
                            double sibHeight = ExistingActualHeight(column);

                            if (sibHeight > maxActualHeight)
                            {
                                maxActualHeight = sibHeight;
                            }

                            Drop(column, _quiet);
                            joinedCount++;
                        }
                    }

                    if (_joinedColumnTexts == null)
                    {
                        _joinedColumnTexts = new Dictionary<Record, List<string>>();
                    }

                    _joinedColumnTexts[record] = colTexts;

                    if (maxActualHeight > 0.0)
                    {
                        if (_joinedMaxActualHeight == null)
                        {
                            _joinedMaxActualHeight = new Dictionary<Record, double>();
                        }

                        _joinedMaxActualHeight[record] = maxActualHeight;
                    }

                    record.Groups.RemoveRange(begin, end - begin + 1);
                    SetText(record, joined.ToString());

                    // Restore the R2018 multi-column anchor point for non-left attachments or reversed column flow.
                    if (
                        joinedCount > 1
                        && Subclass(record.Groups, "AcDbMText", out int bodyStart, out int bodyEnd)
                        && ReadColumnInfoOffsetParams(
                            record.Groups,
                            out double colWidth,
                            out double colGutter,
                            out bool reversed
                        )
                    )
                    {
                        int attachment = Whole(ValueOf(record.Groups, bodyStart, bodyEnd, 71, "1"), 1);
                        double shift0 = ColumnOffset(0, joinedCount, attachment, reversed, colWidth, colGutter);

                        if (Math.Abs(shift0) > 1E-12)
                        {
                            GeoVector3 dir = MTextDirection(record.Groups, bodyStart, bodyEnd);
                            ShiftMTextLocation(record.Groups, bodyStart, bodyEnd, dir.Multiply(-shift0));
                        }
                    }
                }
            }
        }

        /// <summary>Reads column width (<c>48</c>), gutter (<c>49</c>), and reversed flag (<c>78</c>) from <c>ACAD_MTEXT_COLUMN_INFO</c>.</summary>
        private static bool ReadColumnInfoOffsetParams(
            List<Group> groups,
            out double colWidth,
            out double colGutter,
            out bool reversed
        )
        {
            colWidth = 0.0;
            colGutter = 0.0;
            reversed = false;
            int begin = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_BEGIN");

            if (begin < 0)
            {
                return false;
            }

            int end = groups.FindIndex(begin, g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_END");

            if (end < 0)
            {
                return false;
            }

            for (int i = begin + 1; i + 1 < end; i++)
            {
                if (groups[i].Code != 1070)
                {
                    continue;
                }

                switch (groups[i].Value.Trim())
                {
                    case "48":
                        Numbers.TryRead(groups[i + 1].Value, out colWidth);
                        i++;
                        break;
                    case "49":
                        Numbers.TryRead(groups[i + 1].Value, out colGutter);
                        i++;
                        break;
                    case "78":
                        reversed = groups[i + 1].Value.Trim() != "0";
                        i++;
                        break;
                }
            }

            return true;
        }

        /// <summary>The text of an MTEXT: its groups 3, each a piece of 250 characters, and its group 1, the last.</summary>
        private static string TextOf(Record record)
        {
            var text = new StringBuilder();

            for (int i = 1; i < record.Groups.Count; i++)
            {
                if (record.Groups[i].Code == 1001)
                {
                    break;
                }

                if (record.Groups[i].Code == 3 || record.Groups[i].Code == 1)
                {
                    text.Append(record.Groups[i].Value);
                }
            }

            return text.ToString();
        }

        /// <summary>Writes the text of an MTEXT in the place of its own, in pieces of 250 characters under group 3 and the rest under group 1.</summary>
        private static void SetText(Record record, string text)
        {
            List<Group> groups = record.Groups;
            int first = -1;

            for (int i = groups.Count - 1; i >= 1; i--)
            {
                if (groups[i].Code == 1001)
                {
                    continue;
                }

                if ((groups[i].Code == 3 || groups[i].Code == 1) && !InData(groups, i))
                {
                    first = i;
                    groups.RemoveAt(i);
                }
            }

            if (first < 0)
            {
                return;
            }

            var made = new List<Group>();
            int at = 0;

            while (text.Length - at > 250)
            {
                int take = ChunkLength(text, at);
                made.Add(new Group(3, text.Substring(at, take)));
                at += take;
            }

            made.Add(new Group(1, text.Substring(at)));
            groups.InsertRange(first, made);
        }

        /// <summary>Whether the group at an index is past the first group of extended data (1001).</summary>
        private static bool InData(List<Group> groups, int index)
        {
            for (int i = 1; i < index; i++)
            {
                if (groups[i].Code == 1001)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gives an MTEXT of the extended data of R2013 and before its columns as the embedded object of R2018 (group
        /// 101 on, after its text): the attachment (70), direction (10) and location (11) of the MTEXT, the width of
        /// all the columns (40 and 42, which the MTEXT's own 41 is given too), the height it was defined at (41), an
        /// estimated actual height (43, counting paragraphs when no existing 43 is present; AutoCAD recomputes on
        /// open), the type (71), count (72), width (44), gutter (45), whether the height is automatic (73) and the flow
        /// reversed (74), and a height (46) for each column the extended data gives one. The extended data of the
        /// columns go. An MTEXT with none is as it is.
        /// </summary>
        private void ColumnsUp(Record record)
        {
            List<Group> groups = record.Groups;
            int begin = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_BEGIN");

            if (begin < 0)
            {
                return;
            }

            int end = groups.FindIndex(begin, g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_END");

            if (end < 0 || !Subclass(groups, "AcDbMText", out int start, out int stop))
            {
                return;
            }

            string type = "1";
            string auto = "0";
            string count = "1";
            string reversed = "0";
            string width = "0.0";
            string gutter = "0.0";
            var heights = new List<string>();

            for (int i = begin + 1; i + 1 < end; i++)
            {
                if (groups[i].Code != 1070)
                {
                    continue;
                }

                string key = groups[i].Value.Trim();
                string value = groups[i + 1].Value;

                switch (key)
                {
                    case "75":
                        type = value.Trim();
                        break;
                    case "79":
                        auto = value.Trim();
                        break;
                    case "76":
                        count = value.Trim();
                        break;
                    case "78":
                        reversed = value.Trim();
                        break;
                    case "48":
                        width = value;
                        break;
                    case "49":
                        gutter = value;
                        break;
                    case "50":
                        // The count of heights, then each as a real: the value is the count, which the loop steps over with the heights.
                        i++;

                        while (i + 1 < end && groups[i + 1].Code == 1040)
                        {
                            heights.Add(groups[++i].Value);
                        }

                        continue;
                }

                i++;
            }

            Numbers.TryRead(width, out double columnWidth);
            Numbers.TryRead(gutter, out double columnGutter);
            Number(count, out int columns);

            double total = columns > 0 ? columns * columnWidth + (columns - 1) * columnGutter : 0.0;
            string attachment = ValueOf(groups, start, stop, 71, "1");
            bool isManual = type == "2" && auto == "0" && heights.Count > 0;
            string defined = isManual ? "0.0" : ValueOf(groups, start, stop, 46, "0.0");

            if (isManual)
            {
                int outerHeightAt = groups.FindIndex(start, stop - start, g => g.Code == 46);

                if (outerHeightAt >= 0)
                {
                    groups[outerHeightAt] = new Group(46, "0.0");
                }
            }

            string dirX;
            string dirY;
            string dirZ;

            if (groups.FindIndex(start, stop - start, g => g.Code == 11 || g.Code == 21 || g.Code == 31) >= 0)
            {
                dirX = ValueOf(groups, start, stop, 11, "1.0");
                dirY = ValueOf(groups, start, stop, 21, "0.0");
                dirZ = ValueOf(groups, start, stop, 31, "0.0");
            }
            else if (groups.FindIndex(start, stop - start, g => g.Code == 50) >= 0)
            {
                GeoVector3 dir = MTextDirection(groups, start, stop);
                dirX = dir.X.ToString("0.0###############", CultureInfo.InvariantCulture);
                dirY = dir.Y.ToString("0.0###############", CultureInfo.InvariantCulture);
                dirZ = dir.Z.ToString("0.0###############", CultureInfo.InvariantCulture);
            }
            else
            {
                dirX = "1.0";
                dirY = "0.0";
                dirZ = "0.0";
            }

            string totalText = total.ToString("0.0###############", CultureInfo.InvariantCulture);
            double actualHeight = ComputeColumnsActualHeight(record, groups, start, stop);

            var embedded = new List<Group>
            {
                new Group(101, "Embedded Object"),
                Whole(70, Whole(attachment, 1)),
                new Group(10, dirX),
                new Group(20, dirY),
                new Group(30, dirZ),
                new Group(11, ValueOf(groups, start, stop, 10, "0.0")),
                new Group(21, ValueOf(groups, start, stop, 20, "0.0")),
                new Group(31, ValueOf(groups, start, stop, 30, "0.0")),
                new Group(40, totalText),
                new Group(41, defined),
                new Group(42, totalText),
                // Estimated actual height (counts paragraphs when no existing 43 is present;
                // AutoCAD recomputes on open).
                new Group(43, FormatReal(actualHeight)),
                Whole(71, Whole(type, 1)),
                Whole(72, columns),
                new Group(44, width),
                new Group(45, gutter),
                Whole(73, Whole(auto, 0)),
                Whole(74, Whole(reversed, 0)),
            };

            foreach (string height in heights)
            {
                embedded.Add(new Group(46, height));
            }

            // The width of the reference rectangle is that of all the columns from R2018.
            int main = groups.FindIndex(start, stop - start, g => g.Code == 41);

            if (main >= 0)
            {
                groups[main] = new Group(41, embedded[8].Value);
            }

            groups.InsertRange(stop, embedded);
            int nowBegin = groups.FindIndex(g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_BEGIN");
            int nowEnd = groups.FindIndex(nowBegin, g => g.Code == 1000 && g.Value == "ACAD_MTEXT_COLUMN_INFO_END");
            groups.RemoveRange(nowBegin, nowEnd - nowBegin + 1);
            TakeDefinedHeightXData(groups);
            RemoveEmptyAcadApp(groups);
        }

        /// <summary>Reads an MTEXT's existing actual height (group <c>43</c> in <c>AcDbMText</c>); nought where absent.</summary>
        private static double ExistingActualHeight(Record record)
        {
            if (
                Subclass(record.Groups, "AcDbMText", out int start, out int stop)
                && record.Groups.FindIndex(start, stop - start, g => g.Code == 43) is int at
                && at >= 0
                && Numbers.TryRead(record.Groups[at].Value, out double h)
                && h > 0.0
            )
            {
                return h;
            }

            return 0.0;
        }

        /// <summary>
        /// Estimates the embedded actual height (group <c>43</c>) for an MTEXT upgraded to R2018: the tallest existing
        /// group <c>43</c> across its columns if present, else the tallest paragraph-counted column content height.
        /// </summary>
        private double ComputeColumnsActualHeight(Record record, List<Group> groups, int start, int stop)
        {
            if (
                _joinedMaxActualHeight != null
                && _joinedMaxActualHeight.TryGetValue(record, out double joinedH)
                && joinedH > 0.0
            )
            {
                return joinedH;
            }

            double ownH = ExistingActualHeight(record);

            if (ownH > 0.0)
            {
                return ownH;
            }

            double textHeight =
                Numbers.TryRead(ValueOf(groups, start, stop, 40, "2.5"), out double th) && th > 0.0 ? th : 2.5;
            double spacingFactor =
                Numbers.TryRead(ValueOf(groups, start, stop, 44, "1.0"), out double sf) && sf > 0.0 ? sf : 1.0;
            bool exactSpacing = Whole(ValueOf(groups, start, stop, 73, "1"), 1) == 2;
            double lineStep = textHeight * (5.0 / 3.0) * spacingFactor;

            List<string> colTexts =
                _joinedColumnTexts != null && _joinedColumnTexts.TryGetValue(record, out List<string> joined)
                    ? joined
                    : new List<string> { TextOf(record) };

            double maxHeight = 0.0;

            foreach (string colText in colTexts)
            {
                if (string.IsNullOrEmpty(colText))
                {
                    continue;
                }

                int lines = SplitParagraphs(colText).Count;

                if (lines <= 0)
                {
                    continue;
                }

                double h = textHeight + (lines - 1) * lineStep + (exactSpacing ? textHeight / 3.0 : 0.0);

                if (h > maxHeight)
                {
                    maxHeight = h;
                }
            }

            return maxHeight;
        }

        /// <summary>A whole number read from a group's value; <paramref name="otherwise"/> where it is none.</summary>
        private static int Whole(string text, int otherwise) => Number(text, out int value) ? value : otherwise;

        /// <summary>The value of the first group of a code in a range of a record's groups; <paramref name="otherwise"/> where it has none.</summary>
        private static string ValueOf(List<Group> groups, int start, int stop, int code, string otherwise)
        {
            int at = groups.FindIndex(start, stop - start, g => g.Code == code);
            return at < 0 ? otherwise : groups[at].Value;
        }

        #endregion
    }
}
