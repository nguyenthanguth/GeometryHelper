using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // Handles of objects present in a source DWG whose types DwgReader does not decode yet; treated as live by audit.
        private HashSet<ulong> _skippedHandles;

        /// <summary>Records handles of unread object types left out when transcoding a DWG so audit treats pointers to them as live.</summary>
        internal void SetSkippedHandles(HashSet<ulong> handles)
        {
            if (handles != null && handles.Count > 0)
            {
                _skippedHandles = handles;
            }
        }

        /// <summary>Whether this file carries handles of unread DWG object types left out by <see cref="Dwg.DwgReader"/>.</summary>
        internal bool HasSkippedHandles => _skippedHandles != null && _skippedHandles.Count > 0;

        /// <summary>The handles of unread DWG object types left out by <see cref="Dwg.DwgReader"/>; null when none were skipped.</summary>
        internal HashSet<ulong> SkippedHandles => _skippedHandles;

        /// <summary>Whether the file has a TABLES section in which table records can be added.</summary>
        internal bool HasTables => Array.Exists(_sections, s => s.Name == "TABLES");

        /// <summary>A file read from bytes <see cref="DxfRecovery"/> has repaired, said in the log as from where they came.</summary>
        internal static DxfFile Recovered(byte[] bytes, int length, string source) =>
            new DxfFile(bytes, length, source);

        /// <summary>What <see cref="DxfDatabase.Audit"/> reads of an entity: the names its head record gives, and what is wrong with its numbers.</summary>
        internal sealed class Audited
        {
            internal string Layer { get; set; }

            internal string Linetype { get; set; }

            internal string TextStyle { get; set; }

            internal string DimStyle { get; set; }

            internal string Block { get; set; }

            /// <summary>Each number found wrong: the record (0 its own, then those that follow it), the index of the group as <see cref="SetValueAt"/> counts it, its code, its text, its kind, and the value it is given.</summary>
            internal List<Tuple<int, int, int, string, DxfRepairKind, string>> Wrong { get; } =
                new List<Tuple<int, int, int, string, DxfRepairKind, string>>();
        }

        /// <summary>
        /// Reads an entity for the audit: the layer (8), linetype (6), text style (7 of a text or attribute), dimension style (3 of
        /// a dimension, leader or tolerance) and block (2 of an INSERT) of its own record, each the first of its code; and the
        /// groups of a number of its records that are no number or not finite, and the count of a LWPOLYLINE or HATCH that is
        /// not the number of its parts, as <see cref="DxfRecovery"/> reads them.
        /// </summary>
        internal Audited Audit(DxfItem item)
        {
            var audited = new Audited();
            string type = item.Type;
            List<Rec> records = RecordsOf(item);

            for (int r = 0; r < records.Count; r++)
            {
                Rec record = records[r];
                var walk = new GroupWalk(record);
                int index = 0;
                bool counted = r == 0 && (type == "LWPOLYLINE" || type == "HATCH");
                bool stopAtBody = BodyReusesLookCodes(type);
                List<int> codes = counted ? new List<int>() : null;
                List<string> values = counted ? new List<string>() : null;
                bool braced = false;
                bool inBody = false;
                bool inData = false;

                while (walk.Next(out int code, out int start, out int end))
                {
                    int kind = DxfRecovery.NumberKind(code);

                    if (kind != 0 && !DxfRecovery.IsPlainNumber(record.Bytes, start, end, kind == 1))
                    {
                        string text = Text(record, start, end);
                        int verdict = DxfRecovery.Classify(text, kind == 1, out string value);

                        if (verdict != 0)
                        {
                            audited.Wrong.Add(
                                Tuple.Create(
                                    r,
                                    index,
                                    code,
                                    text,
                                    verdict == 2 ? DxfRepairKind.NonFiniteNumber : DxfRepairKind.BadNumber,
                                    value
                                )
                            );
                        }
                    }

                    if (r == 0 && !inData)
                    {
                        if (code == 1001)
                        {
                            inData = true;
                        }
                        else if (code == 102)
                        {
                            braced = StartsWithBrace(record, start, end);
                        }
                        else if (!braced)
                        {
                            if (code == 100 && !ValueIs(record, new Pair(code, 0, start, end, 0), "AcDbEntity"))
                            {
                                inBody = true;
                            }
                            else
                            {
                                Take(audited, type, code, record, start, end, !(stopAtBody && inBody));
                            }
                        }
                    }

                    if (counted)
                    {
                        codes.Add(code);
                        values.Add(code == 90 || code == 91 ? Text(record, start, end) : null);
                    }

                    index++;
                }

                int should = 0;
                int at = counted ? DxfRecovery.WrongCount(type, codes, values, out should) : -1;

                if (at >= 0)
                {
                    audited.Wrong.Add(
                        Tuple.Create(
                            0,
                            at,
                            codes[at],
                            values[at],
                            type == "HATCH" ? DxfRepairKind.WrongLoopCount : DxfRepairKind.WrongVertexCount,
                            should.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        )
                    );
                }
            }

            return audited;
        }

        private void Take(Audited audited, string type, int code, Rec record, int start, int end, bool common)
        {
            switch (code)
            {
                case 8 when common && audited.Layer == null:
                    audited.Layer = DxfReader.NameOf(Text(record, start, end));
                    break;
                case 6 when common && audited.Linetype == null:
                    audited.Linetype = DxfReader.NameOf(Text(record, start, end));
                    break;
                case 7
                    when audited.TextStyle == null
                        && (type == "TEXT" || type == "MTEXT" || type == "ATTRIB" || type == "ATTDEF"):
                    audited.TextStyle = DxfReader.NameOf(Text(record, start, end));
                    break;
                case 3
                    when audited.DimStyle == null
                        && (
                            type == "DIMENSION"
                            || type == "ARC_DIMENSION"
                            || type == "LARGE_RADIAL_DIMENSION"
                            || type == "LEADER"
                            || type == "TOLERANCE"
                        ):
                    audited.DimStyle = DxfReader.NameOf(Text(record, start, end));
                    break;
                case 2 when audited.Block == null && type == "INSERT":
                    audited.Block = DxfReader.NameOf(Text(record, start, end));
                    break;
            }
        }

        /// <summary>The names the CLASSES section gives the entities and objects it declares (group 1), letters of either case the same.</summary>
        internal HashSet<string> ClassNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Section section in _sections)
            {
                foreach (Rec record in section.Name == "CLASSES" ? Inside(section) : new List<Rec>())
                {
                    if (record.Type == "CLASS")
                    {
                        names.Add((Record(record).Text(1) ?? string.Empty).Trim());
                    }
                }
            }

            return names;
        }

        /// <summary>
        /// The entries of the dictionaries of the OBJECTS section that are broken: a name (3) with no pointer (350 or 360) after
        /// it, a pointer with no name before it, a pointer that is not a handle (not hexadecimal, or nought), or a pointer to a
        /// handle that no live record of the file holds (excluding handles of unread DWG object types recorded by
        /// <see cref="SetSkippedHandles"/>, which exist in the source DWG). For each, the dictionary's item, the index of its
        /// first group and how many groups it is, as <see cref="RemoveGroupAt"/> counts them, the name and the pointer (either
        /// null where there is none). In the order of the file, and in each dictionary from its last entry back, so that they
        /// are taken out in that order.
        /// </summary>
        internal List<Tuple<DxfItem, int, int, string, string>> BrokenEntries()
        {
            var broken = new List<Tuple<DxfItem, int, int, string, string>>();
            HashSet<ulong> handles = null;

            foreach (Section section in _sections)
            {
                foreach (Rec record in section.Name == "OBJECTS" ? Inside(section) : new List<Rec>())
                {
                    if (!IsDictionaryRecord(record))
                    {
                        continue;
                    }

                    if (handles == null)
                    {
                        handles = LiveHandles();
                    }

                    var found = new List<Tuple<DxfItem, int, int, string, string>>();
                    WalkDictionaryEntries(record, out string handle, (nameIndex, pointerIndex, nameText, pointerText) =>
                    {
                        if (pointerIndex < 0)
                        {
                            found.Add(
                                Tuple.Create<DxfItem, int, int, string, string>(null, nameIndex, 1, nameText, null)
                            );
                        }
                        else if (nameIndex < 0)
                        {
                            found.Add(
                                Tuple.Create<DxfItem, int, int, string, string>(
                                    null,
                                    pointerIndex,
                                    1,
                                    null,
                                    pointerText
                                )
                            );
                        }
                        else if (
                            !DxfRecovery.TryHex(pointerText, out ulong pointed)
                            || pointed == 0
                            || !handles.Contains(pointed)
                        )
                        {
                            if (pointerIndex == nameIndex + 1)
                            {
                                found.Add(
                                    Tuple.Create<DxfItem, int, int, string, string>(
                                        null,
                                        nameIndex,
                                        2,
                                        nameText,
                                        pointerText
                                    )
                                );
                            }
                            else
                            {
                                found.Add(
                                    Tuple.Create<DxfItem, int, int, string, string>(null, nameIndex, 1, nameText, null)
                                );
                                found.Add(
                                    Tuple.Create<DxfItem, int, int, string, string>(
                                        null,
                                        pointerIndex,
                                        1,
                                        null,
                                        pointerText
                                    )
                                );
                            }
                        }
                    });

                    DxfItem item = found.Count > 0 ? ObjectItem(handle) : null;

                    for (int i = found.Count - 1; i >= 0 && item != null; i--)
                    {
                        broken.Add(Tuple.Create(item, found[i].Item2, found[i].Item3, found[i].Item4, found[i].Item5));
                    }
                }
            }

            return broken;
        }

        /// <summary>Whether any dictionary in OBJECTS has an entry pointing at a handle in <paramref name="skipped"/> that no live record holds.</summary>
        internal bool HasSkippedDictionaryEntries(HashSet<ulong> skipped)
        {
            if (skipped == null || skipped.Count == 0)
            {
                return false;
            }

            HashSet<ulong> live = null;

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    if (!IsDictionaryRecord(record))
                    {
                        continue;
                    }

                    bool hit = false;
                    WalkDictionaryEntries(record, out _, (nameIndex, pointerIndex, _, pointerText) =>
                    {
                        if (
                            !hit
                            && IsSkippedHandleTarget(nameIndex, pointerIndex, pointerText, skipped, out ulong pointed)
                        )
                        {
                            if (live == null)
                            {
                                live = LiveHandles(false);
                            }

                            if (!live.Contains(pointed))
                            {
                                hit = true;
                            }
                        }
                    });

                    if (hit)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Removes every paired dictionary entry (name 3 + pointer 350/360) in OBJECTS whose target handle is in
        /// <paramref name="skipped"/> and not held by any live record, keeping every other byte of the file verbatim.
        /// </summary>
        internal void RemoveSkippedDictionaryEntries(HashSet<ulong> skipped)
        {
            if (skipped == null || skipped.Count == 0)
            {
                return;
            }

            HashSet<ulong> live = LiveHandles(false);

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    if (!IsDictionaryRecord(record))
                    {
                        now = null;
                        return false;
                    }

                    HashSet<int> drop = null;
                    WalkDictionaryEntries(record, out _, (nameIndex, pointerIndex, _, pointerText) =>
                    {
                        if (
                            IsSkippedHandleTarget(nameIndex, pointerIndex, pointerText, skipped, out ulong pointed)
                            && !live.Contains(pointed)
                        )
                        {
                            (drop ?? (drop = new HashSet<int>())).Add(nameIndex);
                            drop.Add(pointerIndex);
                        }
                    });

                    if (drop == null)
                    {
                        now = null;
                        return false;
                    }

                    List<Pair> pairs = PairsOf(record);
                    var b = new Builder(this);
                    int counted = 0;

                    for (int i = 0; i < pairs.Count; i++)
                    {
                        if (i == 0 || pairs[i].Code == 999 || !drop.Contains(counted++))
                        {
                            b.Raw(record, pairs[i]);
                        }
                    }

                    now = b.Done(record.Type);
                    return true;
                });
            }
        }

        private static bool IsDictionaryRecord(Rec record) =>
            record.Type == "DICTIONARY" || record.Type == "ACDBDICTIONARYWDFLT";

        /// <summary>
        /// Whether a paired dictionary entry points at a non-zero handle in <paramref name="skipped"/>.
        /// </summary>
        private static bool IsSkippedHandleTarget(
            int nameIndex,
            int pointerIndex,
            string pointerText,
            HashSet<ulong> skipped,
            out ulong pointed
        )
        {
            if (
                nameIndex >= 0
                && pointerIndex >= 0
                && DxfRecovery.TryHex(pointerText, out pointed)
                && pointed != 0
                && skipped.Contains(pointed)
            )
            {
                return true;
            }

            pointed = 0;
            return false;
        }

        /// <summary>
        /// Walks the <c>AcDbDictionary</c> name (3) and pointer (350/360) entries of one dictionary record, giving each
        /// entry's group indices (or -1 when half of a pair is missing), name text and trimmed pointer text, and the
        /// record's own handle (group 5).
        /// </summary>
        private void WalkDictionaryEntries(Rec record, out string handle, Action<int, int, string, string> visit)
        {
            var walk = new GroupWalk(record);
            bool own = false;
            bool braced = false;
            int index = 0;
            int name = -1;
            string named = null;
            handle = null;

            while (walk.Next(out int code, out int start, out int end))
            {
                string text =
                    code == 5 || code == 100 || code == 3 || code == 350 || code == 360
                        ? Text(record, start, end)
                        : null;

                if (code == 5 && handle == null && !own)
                {
                    handle = text.Trim();
                }
                else if (code == 1001)
                {
                    own = false;
                }
                else if (code == 100)
                {
                    own = text.Trim() == "AcDbDictionary";
                }
                else if (code == 102)
                {
                    braced = StartsWithBrace(record, start, end);
                }
                else if (own && !braced && (code == 3 || code == 350 || code == 360))
                {
                    bool pointer = code != 3;

                    if (name >= 0 && !pointer)
                    {
                        visit(name, -1, named, null);
                    }
                    else if (pointer)
                    {
                        visit(name, index, named, text.Trim());
                    }

                    name = pointer ? -1 : index;
                    named = pointer ? null : text;
                }

                index++;
            }

            if (name >= 0)
            {
                visit(name, -1, named, null);
            }
        }

        /// <summary>The non-zero handles of every live record across TABLES, BLOCKS, ENTITIES and OBJECTS, optionally including handles of unread DWG object types left out by <see cref="Dwg.DwgReader"/>.</summary>
        private HashSet<ulong> LiveHandles(bool includeSkipped = true)
        {
            var handles =
                includeSkipped && _skippedHandles != null ? new HashSet<ulong>(_skippedHandles) : new HashSet<ulong>();

            foreach (Section section in _sections)
            {
                if (
                    section.Name != "TABLES"
                    && section.Name != "BLOCKS"
                    && section.Name != "ENTITIES"
                    && section.Name != "OBJECTS"
                )
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    if (record.Type != "ENDTAB" && HandleOf(record, out ulong handle) && handle != 0)
                    {
                        handles.Add(handle);
                    }
                }
            }

            return handles;
        }

        /// <summary>
        /// Applies the handle, owner and <c>$HANDSEED</c> repairs computed by <see cref="DxfRecovery.RunAudit"/> directly to
        /// this open file in place, updating cached items and handle indexes.
        /// </summary>
        internal void ApplyAuditRepairs(List<DxfRecovery.RecordEdit> edits, ulong newHandseed, ulong maxHandle)
        {
            bool touchedObjects = false;
            bool touchedTables = false;
            bool touchedEntities = false;
            bool touchedBlocks = false;

            if (edits.Count > 0)
            {
                var bySection = new Dictionary<int, Dictionary<int, DxfRecovery.RecordEdit>>();

                foreach (DxfRecovery.RecordEdit edit in edits)
                {
                    if (edit.SectionIndex < 0 || edit.SectionIndex >= _sections.Length)
                    {
                        continue;
                    }

                    if (!bySection.TryGetValue(edit.SectionIndex, out Dictionary<int, DxfRecovery.RecordEdit> map))
                    {
                        map = new Dictionary<int, DxfRecovery.RecordEdit>();
                        bySection.Add(edit.SectionIndex, map);
                    }

                    map[edit.RecordIndex] = edit;
                }

                foreach (KeyValuePair<int, Dictionary<int, DxfRecovery.RecordEdit>> pair in bySection)
                {
                    Section section = _sections[pair.Key];
                    Dictionary<int, DxfRecovery.RecordEdit> map = pair.Value;
                    int recIndex = 0;

                    VisitInside(section, (Rec record, out Rec? now) =>
                    {
                        int current = recIndex++;

                        if (map.TryGetValue(current, out DxfRecovery.RecordEdit edit))
                        {
                            now = RewriteAuditRecord(record, edit);
                            return true;
                        }

                        now = null;
                        return false;
                    });

                    touchedObjects |= section.Name == "OBJECTS";
                    touchedTables |= section.Name == "TABLES";
                    touchedEntities |= section.Name == "ENTITIES";
                    touchedBlocks |= section.Name == "BLOCKS";
                }
            }

            if (newHandseed != 0)
            {
                KnowHandles();
                SetHeader(
                    "$HANDSEED",
                    new[]
                    {
                        new DxfTypedValue(
                            5,
                            newHandseed.ToString("X", System.Globalization.CultureInfo.InvariantCulture)
                        ),
                    }
                );
                _mostHandle = Math.Max(_mostHandle, maxHandle);
                _seed = Math.Max(_seed, newHandseed);
                _nextHandle = Math.Max(_nextHandle, newHandseed);
            }

            if (touchedEntities && _drawing.IsValueCreated)
            {
                Drawing drawing = _drawing.Value;
                RefreshAuditItems(drawing.Model);
                RefreshAuditItems(drawing.Paper);
            }

            if (touchedBlocks && _blocks.IsValueCreated)
            {
                foreach (DxfFileBlock block in _blocks.Value.Values)
                {
                    block.Head?.Changed(block.Head.Type);
                    block.Tail?.Changed(block.Tail.Type);
                    RefreshAuditItems(block.Items);
                }
            }

            if (touchedTables)
            {
                _ownerKnown = false;

                if (_tableItems != null)
                {
                    lock (_tableItemsMade)
                    {
                        foreach (List<DxfItem> list in _tableItems.Values)
                        {
                            foreach (DxfItem item in list)
                            {
                                item.Changed(item.Type);
                            }
                        }
                    }
                }
            }

            if (touchedObjects && _objectItems != null)
            {
                RefreshObjectIndex();
            }

            if (edits.Count > 0 || newHandseed != 0)
            {
                Edited();
            }
        }

        private static void RefreshAuditItems(DxfSpace space)
        {
            if (space == null)
            {
                return;
            }

            for (int i = 0; i < space.Count; i++)
            {
                DxfItem item = space[i];
                item.Changed(item.Type);
            }
        }

        private Rec RewriteAuditRecord(Rec record, DxfRecovery.RecordEdit edit)
        {
            List<Pair> pairs = PairsOf(record);
            int handleAt = -1;
            int ownerAt = -1;
            int depth = 0;

            for (int i = 1; i < pairs.Count; i++)
            {
                int code = pairs[i].Code;

                if (code == 100)
                {
                    break;
                }

                if (code == 102)
                {
                    if (Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal))
                    {
                        depth++;
                    }
                    else if (depth > 0)
                    {
                        depth--;
                    }
                }
                else if (edit.NewHandle != null && handleAt < 0 && code == edit.HandleCode)
                {
                    handleAt = i;
                }
                else if (edit.NewOwner != null && ownerAt < 0 && code == 330 && depth == 0)
                {
                    ownerAt = i;
                }
            }

            var b = new Builder(this);

            for (int i = 0; i < pairs.Count; i++)
            {
                if (i == handleAt)
                {
                    b.Raw(record, pairs[i].Start, pairs[i].ValueStart);
                    b.Value(edit.NewHandle);
                    b.Raw(record, pairs[i].ValueEnd, pairs[i].End);
                }
                else if (i == ownerAt)
                {
                    b.Raw(record, pairs[i].Start, pairs[i].ValueStart);
                    b.Value(edit.NewOwner);
                    b.Raw(record, pairs[i].ValueEnd, pairs[i].End);
                }
                else
                {
                    b.Raw(record, pairs[i]);
                }

                if (i == 0 && edit.NewHandle != null && handleAt < 0)
                {
                    b.Group(edit.HandleCode, edit.NewHandle);
                }
            }

            return b.Done(record.Type);
        }
    }
}
