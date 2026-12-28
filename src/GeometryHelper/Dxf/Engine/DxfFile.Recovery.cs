using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // Handles of objects present in a source DWG whose types DwgReader does not decode yet; treated as live by audit.
        private HashSet<ulong> _skippedHandles;

        /// <summary>The objects of a source DWG that were broken and left out, how many of each type; null for none.</summary>
        internal IReadOnlyDictionary<string, int> BrokenObjects { get; set; }

        /// <summary>What the reading of the file left out or mended, as <see cref="DxfDatabase.Unread"/> gives it; null for nothing.</summary>
        internal IReadOnlyList<DxfUnread> ReadLosses { get; set; }

        /// <summary>
        /// The objects and entities of a source DWG that are not read: kept as that file holds them, for a DWG saved of the
        /// drawing, or, an entity that cannot be kept, only named where the drawing is saved; null for none.
        /// </summary>
        internal List<Dwg.DwgRawObject> RawObjects
        {
            get => _rawObjects;
            set
            {
                _rawObjects = value;
                _skippedNotKept = null;
                _unreadUses = null;
                _unreadNamed = null;
                _unreadLayers = null;
                _layersDrawnOnAt = -1;
            }
        }

        private List<Dwg.DwgRawObject> _rawObjects;

        /// <summary>
        /// The handles of <see cref="SkippedHandles"/> that are of no kept object, whose pointers a step of an undo list leaves
        /// out as every save does; null where none were skipped. Made once, as the two lists are set once.
        /// </summary>
        internal HashSet<ulong> SkippedNotKept
        {
            get
            {
                if (_skippedHandles == null || _rawObjects == null)
                {
                    return _skippedHandles;
                }

                if (_skippedNotKept == null)
                {
                    var rest = new HashSet<ulong>(_skippedHandles);

                    foreach (Dwg.DwgRawObject kept in _rawObjects)
                    {
                        if (kept.Bytes != null)
                        {
                            rest.Remove(kept.Handle);
                        }
                    }

                    _skippedNotKept = rest;
                }

                return _skippedNotKept;
            }
        }

        private HashSet<ulong> _skippedNotKept;

        private HashSet<ulong> _unreadUses;
        private int _unreadUsesAt = -1;

        // What the whole list names and the layers its entities are on, whoever owns them: made once for a list, which is
        // never changed in place.
        private HashSet<ulong> _unreadNamed;
        private HashSet<ulong> _unreadLayers;

        /// <summary>
        /// Whether anything kept names the handle, its owner there or not: what <see cref="UnreadUses"/> can hold. It reads
        /// nothing of the file, so that a question asked of thousands of records, one erased after another, walks no records.
        /// </summary>
        internal bool NamedByUnread(ulong handle)
        {
            if (_rawObjects == null)
            {
                return false;
            }

            if (_unreadNamed == null)
            {
                var named = new HashSet<ulong>();

                foreach (Dwg.DwgRawObject kept in _rawObjects)
                {
                    kept.AddNamedHandles(named);
                }

                named.Remove(0);
                _unreadNamed = named;
            }

            return _unreadNamed.Contains(handle);
        }

        /// <summary>
        /// The handles of the layers the entities kept are on, of those whose block the file still has: what a layer has on it
        /// beside the entities of the drawing. Empty where nothing is kept.
        /// </summary>
        internal HashSet<ulong> UnreadEntityLayers()
        {
            if (_unreadLayers == null)
            {
                _unreadLayers = new HashSet<ulong>();

                foreach (Dwg.DwgRawObject kept in _rawObjects ?? new List<Dwg.DwgRawObject>())
                {
                    if (kept.Entity != null)
                    {
                        _unreadLayers.Add(kept.Entity.Layer);
                    }
                }
            }

            var there = new HashSet<ulong>();

            if (_unreadLayers.Count > 0)
            {
                foreach (Dwg.DwgRawObject kept in Standing(_rawObjects))
                {
                    if (kept.Entity != null)
                    {
                        there.Add(kept.Entity.Layer);
                    }
                }
            }

            return there;
        }

        /// <summary>
        /// The handles the objects and entities kept as a DWG held them name, of those whose owner the file still has: a
        /// layer, a linetype, a style or a block among them is in use. Empty where nothing is kept.
        /// </summary>
        internal HashSet<ulong> UnreadUses()
        {
            if (_unreadUses != null && _unreadUsesAt == _editCount)
            {
                return _unreadUses;
            }

            var uses = new HashSet<ulong>();
            List<Dwg.DwgRawObject> standing = Standing(_rawObjects);

            foreach (Dwg.DwgRawObject kept in standing)
            {
                kept.AddNamedHandles(uses);
            }

            uses.Remove(0);
            _unreadUses = uses;
            _unreadUsesAt = _editCount;
            return uses;
        }

        // Those of the kept whose owner is a record of the file still.
        private List<Dwg.DwgRawObject> Standing(List<Dwg.DwgRawObject> kept)
        {
            var standing = new List<Dwg.DwgRawObject>();

            if (kept == null)
            {
                return standing;
            }

            var owners = new HashSet<ulong>();

            foreach (Dwg.DwgRawObject one in kept)
            {
                owners.Add(one.Owner);
            }

            var there = new HashSet<ulong>();

            foreach (Rec record in Current(0, _starts.Length))
            {
                if (HandleOf(record, out ulong handle) && owners.Contains(handle))
                {
                    there.Add(handle);
                }
            }

            foreach (Dwg.DwgRawObject one in kept)
            {
                if (there.Contains(one.Owner))
                {
                    standing.Add(one);
                }
            }

            return standing;
        }

        /// <summary>The handles of the entities the block of the record <paramref name="block"/> keeps as a DWG held them; null for none.</summary>
        internal List<ulong> UnreadEntityHandles(string block)
        {
            if (_rawObjects == null || !TryHex(block?.Trim(), out ulong owner))
            {
                return null;
            }

            List<ulong> handles = null;

            foreach (Dwg.DwgRawObject one in _rawObjects)
            {
                if (one.Entity != null && one.Owner == owner)
                {
                    (handles ?? (handles = new List<ulong>())).Add(one.Handle);
                }
            }

            return handles;
        }

        /// <summary>The DXF names of the entities the block of the record <paramref name="block"/> keeps as a DWG held them; null for none.</summary>
        internal List<string> UnreadEntityNames(string block)
        {
            if (_rawObjects == null || !TryHex(block?.Trim(), out ulong owner))
            {
                return null;
            }

            List<string> names = null;

            foreach (Dwg.DwgRawObject one in _rawObjects)
            {
                if (one.Entity != null && one.Owner == owner)
                {
                    (names ?? (names = new List<string>())).Add(one.Name);
                }
            }

            return names;
        }

        /// <summary>Records handles of unread object types left out when transcoding a DWG so audit treats pointers to them as live.</summary>
        internal void SetSkippedHandles(HashSet<ulong> handles)
        {
            if (handles != null && handles.Count > 0)
            {
                _skippedHandles = handles;
                _skippedOriginals = null;
                _skippedNotKept = null;
            }
        }

        /// <summary>Whether this file carries handles of unread DWG object types left out by <see cref="Dwg.DwgReader"/>.</summary>
        internal bool HasSkippedHandles => _skippedHandles != null && _skippedHandles.Count > 0;

        /// <summary>The handles of unread DWG object types left out by <see cref="Dwg.DwgReader"/>; null when none were skipped.</summary>
        internal HashSet<ulong> SkippedHandles => _skippedHandles;

        /// <summary>Whether the file has a TABLES section in which table records can be added.</summary>
        internal bool HasTables => HasSection("TABLES");

        /// <summary>Whether the file read has a section of the name, as <c>BLOCKS</c>.</summary>
        internal bool HasSection(string name) => Array.Exists(_sections, s => s.Name == name);

        /// <summary>A file read from bytes <see cref="DxfRecovery"/> has repaired, said in the log as from where they came.</summary>
        internal static DxfFile Recovered(byte[] bytes, int length, string source, CancellationToken stop = default) =>
            new DxfFile(bytes, length, source, null, stop);

        /// <summary>What <see cref="DxfDatabase.Audit(bool)"/> reads of an entity: the names its head record gives, and what is wrong with its numbers.</summary>
        internal sealed class Audited
        {
            internal string Layer { get; set; }

            internal string Linetype { get; set; }

            internal string TextStyle { get; set; }

            internal string DimStyle { get; set; }

            internal string Block { get; set; }

            /// <summary>The layers, linetypes and text styles the vertices and attributes of the entity name, each with the kind a missing one is reported as, in the order of the records.</summary>
            internal List<KeyValuePair<DxfRepairKind, string>> OfParts { get; } =
                new List<KeyValuePair<DxfRepairKind, string>>();

            /// <summary>Each number found wrong: the record (0 its own, then those that follow it), the index of the group as <see cref="SetValueAt"/> counts it, its code, its text, its kind, and the value it is given.</summary>
            internal List<Tuple<int, int, int, string, DxfRepairKind, string>> Wrong { get; } =
                new List<Tuple<int, int, int, string, DxfRepairKind, string>>();
        }

        /// <summary>
        /// Reads an entity for the audit: the layer (8), linetype (6), text style (7 of a text or attribute), dimension style (3 of
        /// a dimension, leader or tolerance) and block (2 of an INSERT) of its own record, each the first of its code; the layer,
        /// linetype and text style of each vertex and attribute that follows it; and the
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

                    if (!inData)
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
                                if (r == 0)
                                {
                                    Take(audited, type, code, record, start, end, !(stopAtBody && inBody));
                                }
                                else
                                {
                                    TakeOfPart(audited, record, code, start, end);
                                }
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

        private void TakeOfPart(Audited audited, Rec record, int code, int start, int end)
        {
            DxfRepairKind? kind =
                code == 8 ? DxfRepairKind.MissingLayer
                : code == 6 ? DxfRepairKind.MissingLinetype
                : code == 7 && record.Type == "ATTRIB" ? DxfRepairKind.MissingTextStyle
                : (DxfRepairKind?)null;

            if (kind != null)
            {
                audited.OfParts.Add(
                    new KeyValuePair<DxfRepairKind, string>(kind.Value, DxfReader.NameOf(Text(record, start, end)))
                );
            }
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
        internal List<Tuple<DxfItem, int, int, string, string>> BrokenEntries(ProgressSteps steps = null)
        {
            var broken = new List<Tuple<DxfItem, int, int, string, string>>();
            HashSet<ulong> handles = null;

            // The named object dictionary, the first object, is held by none: an entry that points at it makes a ring.
            ulong root = 0;

            foreach (Section section in _sections)
            {
                foreach (Rec record in section.Name == "OBJECTS" ? Inside(section) : new List<Rec>())
                {
                    steps?.Check();

                    if (!IsDictionaryRecord(record))
                    {
                        continue;
                    }

                    if (handles == null)
                    {
                        handles = LiveHandles(steps: steps);
                        HandleOf(record, out root);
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
                            || pointed == root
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

        private static readonly byte[] AcadReactorsBytes = Encoding.ASCII.GetBytes("{ACAD_REACTORS");

        // The group code of a handle of extended data, as it stands in the line of a record that has one.
        private static readonly byte[] DataHandleBytes = Encoding.ASCII.GetBytes("1005");

        private readonly struct ByteRange
        {
            internal ByteRange(int start, int end, bool zero = false)
            {
                Start = start;
                End = end;
                Zero = zero;
            }

            internal int Start { get; }

            internal int End { get; }

            /// <summary>Whether a 0, the handle of nothing, is written where the bytes left out stood.</summary>
            internal bool Zero { get; }
        }

        /// <summary>
        /// Saves the file to <paramref name="path"/> while streaming out paired dictionary entries (name 3 + pointer
        /// 350/360 in OBJECTS) and persistent reactor entries (330 in <c>{ACAD_REACTORS</c>, dropping the brace group when
        /// emptied) that point at handles in <paramref name="skipped"/> held by no live record, without copying or
        /// modifying the in-memory file. A handle of extended data (1005) that names one is written as nought, as AutoCAD
        /// 2021's AUDIT would set it.
        /// </summary>
        internal void SaveWithoutSkipped(string path, HashSet<ulong> skipped)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                SaveWithoutSkipped(file, skipped);
            }
        }

        /// <summary>
        /// Saves the file to <paramref name="stream"/> while omitting dictionary entries and persistent reactors pointing
        /// at handles in <paramref name="skipped"/> held by no live record, as <see cref="SaveWithoutSkipped(string, HashSet{ulong})"/>
        /// describes it.
        /// </summary>
        internal void SaveWithoutSkipped(Stream stream, HashSet<ulong> skipped)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            FlushToWrite();
            using IDisposable without = LeavingOutUnused();
            HashSet<ulong> absent = AbsentSkippedHandles(skipped);

            if (absent == null)
            {
                if (_slots == null)
                {
                    stream.Write(_bytes, 0, _length);
                }
                else
                {
                    WriteEdited(stream);
                }

                return;
            }

            EachSliceWithoutSkipped(0, skipped, absent, stream.Write, true);
        }

        /// <summary>
        /// Gets the decoded text of the file as <see cref="SaveWithoutSkipped(Stream, HashSet{ulong})"/> writes it,
        /// without modifying the in-memory file; where <paramref name="zeroData"/> is false the handles of extended data stay,
        /// as a step of an undo list keeps them.
        /// </summary>
        internal string ToTextWithoutSkipped(HashSet<ulong> skipped, bool zeroData = true)
        {
            Flush();
            HashSet<ulong> absent = AbsentSkippedHandles(skipped);

            if (absent == null)
            {
                return ToText();
            }

            // A step of an undo list keeps the unused styles of references: only what is written for others leaves them out.
            using (IDisposable without = zeroData ? LeavingOutUnused() : null)
            using (var saved = new MemoryStream(_length))
            {
                EachSliceWithoutSkipped(_decoding.Start, skipped, absent, saved.Write, zeroData);
                return _decoding.GetString(saved.GetBuffer(), 0, (int)saved.Length);
            }
        }

        /// <summary>
        /// What saving without the skipped handles reads of the records of the file as it was read, which no edit changes: where
        /// the records are that can lose a pointer, and which of the skipped handles they hold themselves. Made once for a set
        /// of handles (a drawing of 608 000 records took 60 ms to read them, at each save), so that a save looks at these and at
        /// the records edited since, and not at every record of the file.
        /// </summary>
        private sealed class SkippedOriginals
        {
            internal SkippedOriginals(
                HashSet<ulong> skipped,
                HashSet<ulong> nonZero,
                ulong[] heldHandles,
                int[] heldSlots,
                int[] dropSlots
            )
            {
                Skipped = skipped;
                Count = skipped.Count;
                NonZero = nonZero;
                HeldHandles = heldHandles;
                HeldSlots = heldSlots;
                DropSlots = dropSlots;
            }

            /// <summary>The set of handles these are made for, and how many it held then.</summary>
            internal HashSet<ulong> Skipped { get; }

            internal int Count { get; }

            /// <summary>The handles of the set that are not 0; null where there are none.</summary>
            internal HashSet<ulong> NonZero { get; }

            /// <summary>The handles of the set that a record as read holds (of TABLES, BLOCKS, ENTITIES or OBJECTS, but an ENDTAB), and the record that holds each.</summary>
            internal ulong[] HeldHandles { get; }

            internal int[] HeldSlots { get; }

            /// <summary>The records as read, in order, that a pointer to one of the set is taken out of.</summary>
            internal int[] DropSlots { get; }
        }

        private SkippedOriginals _skippedOriginals;

        /// <summary>
        /// The records as read of the file that <paramref name="skipped"/> concerns, read once for the set and for as long as the
        /// file is saved with the same set (the set is not changed once it is given to the file, as DwgReader leaves it).
        /// </summary>
        private SkippedOriginals OriginalsOf(HashSet<ulong> skipped)
        {
            SkippedOriginals found = Volatile.Read(ref _skippedOriginals);

            if (found != null && ReferenceEquals(found.Skipped, skipped) && found.Count == skipped.Count)
            {
                return found;
            }

            HashSet<ulong> nonZero = null;

            foreach (ulong h in skipped)
            {
                if (h != 0)
                {
                    (nonZero ?? (nonZero = new HashSet<ulong>())).Add(h);
                }
            }

            var heldHandles = new List<ulong>();
            var heldSlots = new List<int>();
            var dropSlots = new List<int>();
            List<ByteRange> drops = null;

            foreach (Section section in _sections)
            {
                int kind = nonZero == null ? 0 : SectionKind(section.Name);

                for (int i = section.First + 1; kind != 0 && i < section.Last; i++)
                {
                    Rec record = Original(i);

                    if (_types[i] != "ENDTAB" && HandleOf(record, out ulong handle) && nonZero.Contains(handle))
                    {
                        heldHandles.Add(handle);
                        heldSlots.Add(i);
                    }

                    if (CollectSkippedDrops(record, kind == 2, nonZero, true, ref drops))
                    {
                        dropSlots.Add(i);
                    }
                }
            }

            found = new SkippedOriginals(
                skipped,
                nonZero,
                heldHandles.ToArray(),
                heldSlots.ToArray(),
                dropSlots.ToArray()
            );
            Volatile.Write(ref _skippedOriginals, found);
            return found;
        }

        /// <summary>1 for a section whose records lose the pointers to skipped handles that are reactors (TABLES, BLOCKS, ENTITIES), 2 for OBJECTS, whose dictionaries lose their entries too, 0 for any other.</summary>
        private static int SectionKind(string name) =>
            name == "OBJECTS" ? 2
            : name == "TABLES" || name == "BLOCKS" || name == "ENTITIES" ? 1
            : 0;

        /// <summary>
        /// The kind (<see cref="SectionKind"/>) of the section the record is in, past its SECTION record; whether it is the
        /// ENDSEC of it. 0 for a record outside the sections saving looks in.
        /// </summary>
        private int SectionKindOf(int record, out bool atSectionLast)
        {
            foreach (Section section in _sections)
            {
                if (record > section.First && record <= section.Last)
                {
                    atSectionLast = record == section.Last;
                    return SectionKind(section.Name);
                }
            }

            atSectionLast = false;
            return 0;
        }

        /// <summary>The places of the file, in order, that hold records written since it was read.</summary>
        private int[] EditedSlotsInOrder()
        {
            if (_editedSlots == null)
            {
                return new int[0];
            }

            var found = new List<int>(_editedSlots.Count);

            foreach (int record in _editedSlots)
            {
                if (_slots[record] != null)
                {
                    found.Add(record);
                }
            }

            found.Sort();

            for (int i = found.Count - 1; i > 0; i--)
            {
                if (found[i] == found[i - 1])
                {
                    found.RemoveAt(i);
                }
            }

            return found.ToArray();
        }

        /// <summary>
        /// The non-zero handles in <paramref name="skipped"/> that no live record across TABLES, BLOCKS, ENTITIES or
        /// OBJECTS holds; null when none remain. A record as read holds what it held when read (<see cref="OriginalsOf"/>)
        /// while no edit has written another in its place; only the records written since are read.
        /// </summary>
        private HashSet<ulong> AbsentSkippedHandles(HashSet<ulong> skipped)
        {
            EndBulkPlace();
            if (skipped == null || skipped.Count == 0)
            {
                return null;
            }

            SkippedOriginals originals = OriginalsOf(skipped);

            if (originals.NonZero == null)
            {
                return null;
            }

            var absent = new HashSet<ulong>(originals.NonZero);

            for (int h = 0; h < originals.HeldHandles.Length; h++)
            {
                if (
                    _slots?[originals.HeldSlots[h]] == null
                    && absent.Remove(originals.HeldHandles[h])
                    && absent.Count == 0
                )
                {
                    return null;
                }
            }

            foreach (int i in EditedSlotsInOrder())
            {
                int kind = SectionKindOf(i, out bool atSectionLast);

                if (kind == 0)
                {
                    continue;
                }

                List<Piece> slot = _slots[i];

                for (int p = 0; p < slot.Count - (atSectionLast ? 1 : 0); p++)
                {
                    foreach (Rec record in slot[p].Records)
                    {
                        if (
                            record.Type != "ENDTAB"
                            && HandleOf(record, out ulong handle)
                            && absent.Remove(handle)
                            && absent.Count == 0
                        )
                        {
                            return null;
                        }
                    }
                }
            }

            return absent;
        }

        /// <summary>
        /// Walks the byte slices of the file from <paramref name="from"/> as <see cref="EachSlice"/> does, omitting
        /// skipped dictionary entries (in OBJECTS) and skipped persistent reactors (<c>{ACAD_REACTORS</c>) as each
        /// record is streamed, so untouched runs are emitted verbatim without copying the file. Only the records as read that
        /// hold such a pointer and the records written since are looked at (<see cref="OriginalsOf"/>): each run between
        /// them is one slice.
        /// </summary>
        private void EachSliceWithoutSkipped(
            int from,
            HashSet<ulong> skipped,
            HashSet<ulong> absent,
            Action<byte[], int, int> take,
            bool zeroData
        )
        {
            EndBulkPlace();
            int run = from;
            List<ByteRange> drops = null;
            int[] dropSlots = OriginalsOf(skipped).DropSlots;
            int[] edited = EditedSlotsInOrder();
            int nextDrop = 0;
            int nextEdited = 0;

            while (nextDrop < dropSlots.Length || nextEdited < edited.Length)
            {
                int i;

                if (
                    nextEdited >= edited.Length
                    || (nextDrop < dropSlots.Length && dropSlots[nextDrop] < edited[nextEdited])
                )
                {
                    i = dropSlots[nextDrop++];
                }
                else
                {
                    i = edited[nextEdited++];

                    if (nextDrop < dropSlots.Length && dropSlots[nextDrop] == i)
                    {
                        nextDrop++;
                    }
                }

                int sectionKind = SectionKindOf(i, out bool atSectionLast);
                List<Piece> slot = _slots?[i];

                if (slot == null)
                {
                    if (sectionKind != 0 && !atSectionLast)
                    {
                        Rec record = Original(i);

                        if (CollectSkippedDrops(record, sectionKind == 2, absent, zeroData, ref drops))
                        {
                            if (_starts[i] > run)
                            {
                                take(_bytes, run, _starts[i] - run);
                            }

                            EmitWithoutDrops(record, drops, take);
                            run = End(i);
                        }
                    }

                    continue;
                }

                if (_starts[i] > run)
                {
                    take(_bytes, run, _starts[i] - run);
                }

                for (int p = 0; p < slot.Count; p++)
                {
                    bool filterPiece = sectionKind != 0 && (!atSectionLast || p < slot.Count - 1);

                    foreach (Rec record in slot[p].Records)
                    {
                        int count = record.End - record.Start;

                        if (count <= 0)
                        {
                            continue;
                        }

                        if (filterPiece && CollectSkippedDrops(record, sectionKind == 2, absent, zeroData, ref drops))
                        {
                            EmitWithoutDrops(record, drops, take);
                        }
                        else
                        {
                            take(record.Bytes, record.Start, count);
                        }
                    }
                }

                run = End(i);
            }

            if (_length > run)
            {
                take(_bytes, run, _length - run);
            }
        }

        // Whether the bytes of a record hold a run of others: its first is looked for, then the rest beside it.
        private static bool ContainsBytes(byte[] bytes, int start, int end, byte[] run)
        {
            int len = run.Length;
            int limit = end - len;

            while (start <= limit)
            {
                int hit = Array.IndexOf(bytes, run[0], start, limit - start + 1);

                if (hit < 0)
                {
                    return false;
                }

                bool match = true;

                for (int j = 1; j < len; j++)
                {
                    if (bytes[hit + j] != run[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return true;
                }

                start = hit + 1;
            }

            return false;
        }

        /// <summary>
        /// Finds the exact byte ranges of pairs to omit from <paramref name="record"/>: paired dictionary entries
        /// (name 3 + pointer 350/360) in OBJECTS and <c>330</c> reactor entries inside <c>{ACAD_REACTORS</c> (plus the
        /// opening and closing 102 lines when emptied) pointing at handles in <paramref name="absent"/>, and the value of the
        /// history pointer (350) of a 3DSOLID that names one, which is written as 0: AutoCAD reads no solid without the group,
        /// and EXPLODE of a block gave nothing for one that named a history the file lacked. From group 1001 on, the extended
        /// data, only the value of a handle (1005) that names one is written as 0, and only where <paramref name="zeroData"/>.
        /// </summary>
        private bool CollectSkippedDrops(
            Rec record,
            bool inObjects,
            HashSet<ulong> absent,
            bool zeroData,
            ref List<ByteRange> drops
        )
        {
            bool isDict = inObjects && IsDictionaryRecord(record);
            bool isGroup = inObjects && record.Type == "GROUP";
            bool isSolid = record.Type == "3DSOLID";
            bool hasReactors = ContainsBytes(record.Bytes, record.Start, record.End, AcadReactorsBytes);

            bool hasData = zeroData && ContainsBytes(record.Bytes, record.Start, record.End, DataHandleBytes);

            if (!isDict && !isGroup && !isSolid && !hasReactors && !hasData)
            {
                return false;
            }

            drops?.Clear();
            byte[] bytes = record.Bytes;
            int end = record.End;
            int at = record.Start;
            bool opened = false;
            bool own = false;
            bool braced = false;
            bool reactors = false;
            int openStart = -1;
            int openEnd = -1;
            int reactorDropAt = 0;
            int kept = 0;
            int taken = 0;
            int nameStart = -1;
            int nameEnd = -1;
            bool data = false;

            while (at < end)
            {
                int pairStart = at;
                int codeEnd = LineEnd(bytes, at, end, out int valueStart);
                TryCode(bytes, at, codeEnd, out int code);
                int valueEnd = LineEnd(bytes, valueStart, end, out at);
                int pairEnd = at;

                if (!opened)
                {
                    opened = true;
                    continue;
                }

                if (code == 999)
                {
                    continue;
                }

                if (code == 1001)
                {
                    if (!hasData)
                    {
                        break;
                    }

                    data = true;
                }

                if (data)
                {
                    if (
                        code == 1005
                        && TryHex(bytes, valueStart, valueEnd, out ulong named)
                        && named != 0
                        && absent.Contains(named)
                    )
                    {
                        (drops ?? (drops = new List<ByteRange>())).Add(new ByteRange(valueStart, valueEnd, true));
                    }

                    continue;
                }

                if (code == 102)
                {
                    if (StartsWithBrace(record, valueStart, valueEnd))
                    {
                        braced = true;
                        reactors =
                            hasReactors
                            && ValueIs(
                                record,
                                new Pair(code, pairStart, valueStart, valueEnd, pairEnd),
                                "{ACAD_REACTORS"
                            );
                        openStart = pairStart;
                        openEnd = pairEnd;
                        reactorDropAt = drops?.Count ?? 0;
                        kept = 0;
                        taken = 0;
                    }
                    else
                    {
                        if (reactors && kept == 0 && taken > 0)
                        {
                            drops.Insert(reactorDropAt, new ByteRange(openStart, openEnd));
                            drops.Add(new ByteRange(pairStart, pairEnd));
                        }

                        braced = false;
                        reactors = false;
                    }

                    continue;
                }

                if (braced)
                {
                    if (reactors)
                    {
                        if (
                            code == 330
                            && TryHex(bytes, valueStart, valueEnd, out ulong reactorHandle)
                            && reactorHandle != 0
                            && absent.Contains(reactorHandle)
                        )
                        {
                            (drops ?? (drops = new List<ByteRange>())).Add(new ByteRange(pairStart, pairEnd));
                            taken++;
                        }
                        else
                        {
                            kept++;
                        }
                    }

                    continue;
                }

                // A group names its members: one that is not in the file is not named, as AutoCAD's AUDIT would take it out.
                if (
                    isGroup
                    && code == 340
                    && TryHex(bytes, valueStart, valueEnd, out ulong member)
                    && member != 0
                    && absent.Contains(member)
                )
                {
                    (drops ?? (drops = new List<ByteRange>())).Add(new ByteRange(pairStart, pairEnd));
                }

                if (isSolid)
                {
                    if (code == 100)
                    {
                        own = ValueIs(record, new Pair(code, pairStart, valueStart, valueEnd, pairEnd), "AcDb3dSolid");
                    }
                    else if (
                        own
                        && code == 350
                        && TryHex(bytes, valueStart, valueEnd, out ulong history)
                        && history != 0
                        && absent.Contains(history)
                    )
                    {
                        (drops ?? (drops = new List<ByteRange>())).Add(new ByteRange(valueStart, valueEnd, true));
                    }
                }

                if (isDict)
                {
                    if (code == 100)
                    {
                        own = ValueIs(
                            record,
                            new Pair(code, pairStart, valueStart, valueEnd, pairEnd),
                            "AcDbDictionary"
                        );
                    }
                    else if (own)
                    {
                        if (code == 3)
                        {
                            nameStart = pairStart;
                            nameEnd = pairEnd;
                        }
                        else if (code == 350 || code == 360)
                        {
                            if (
                                nameStart >= 0
                                && TryHex(bytes, valueStart, valueEnd, out ulong pointed)
                                && pointed != 0
                                && absent.Contains(pointed)
                            )
                            {
                                (drops ?? (drops = new List<ByteRange>())).Add(new ByteRange(nameStart, nameEnd));
                                drops.Add(new ByteRange(pairStart, pairEnd));
                            }

                            nameStart = -1;
                        }
                    }
                }
            }

            if (drops == null || drops.Count == 0)
            {
                return false;
            }

            for (int d = 1; d < drops.Count; d++)
            {
                if (drops[d].Start < drops[d - 1].End)
                {
                    drops.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End));
                    break;
                }
            }

            return true;
        }

        private static readonly byte[] NoHandle = { (byte)'0' };

        private static void EmitWithoutDrops(Rec record, List<ByteRange> drops, Action<byte[], int, int> take)
        {
            int pos = record.Start;

            for (int d = 0; d < drops.Count; d++)
            {
                ByteRange drop = drops[d];

                if (drop.Start > pos)
                {
                    take(record.Bytes, pos, drop.Start - pos);
                }

                if (drop.Zero)
                {
                    take(NoHandle, 0, NoHandle.Length);
                }

                if (drop.End > pos)
                {
                    pos = drop.End;
                }
            }

            if (record.End > pos)
            {
                take(record.Bytes, pos, record.End - pos);
            }
        }

        private static bool IsDictionaryRecord(Rec record) =>
            record.Type == "DICTIONARY" || record.Type == "ACDBDICTIONARYWDFLT";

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
        private HashSet<ulong> LiveHandles(bool includeSkipped = true, ProgressSteps steps = null)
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
                    steps?.Check();

                    if (record.Type != "ENDTAB" && HandleOf(record, out ulong handle) && handle != 0)
                    {
                        handles.Add(handle);
                    }
                }
            }

            return handles;
        }

        /// <summary>
        /// The place in the sections of the file as it was read of the section of a name that is the <paramref name="ordinal"/>th
        /// of that name (0 for the first); -1 where the file as read has none, as one made since (a TABLES for the active
        /// viewport of a drawing that had none) is not among them.
        /// </summary>
        private int SectionOf(string name, int ordinal)
        {
            for (int s = 0; s < _sections.Length; s++)
            {
                if (_sections[s].Name == name && ordinal-- == 0)
                {
                    return s;
                }
            }

            return -1;
        }

        /// <summary>
        /// Applies the handle, owner and <c>$HANDSEED</c> repairs computed by <see cref="DxfRecovery.RunAudit"/> directly to
        /// this open file in place, updating cached items and handle indexes. Gives the edits it did not apply: those of a section
        /// the file as read has not, or of a record it has no place for.
        /// </summary>
        internal List<DxfRecovery.RecordEdit> ApplyAuditRepairs(
            List<DxfRecovery.RecordEdit> edits,
            ulong newHandseed,
            ulong maxHandle
        )
        {
            var applied = new HashSet<DxfRecovery.RecordEdit>();
            bool touchedObjects = false;
            bool touchedTables = false;
            bool touchedEntities = false;
            bool touchedBlocks = false;

            if (edits.Count > 0)
            {
                // A repair may give an entity another handle where it stands, which an order kept would go on writing.
                ForgetDrawOrders();
                var bySection = new Dictionary<int, Dictionary<int, DxfRecovery.RecordEdit>>();

                foreach (DxfRecovery.RecordEdit edit in edits)
                {
                    // The section is found by its name, as the audit read it from the file saved, which may hold a section the
                    // file as read does not (the TABLES made for an active viewport): a record of one it has not is left as it is.
                    int at = SectionOf(edit.SectionName, edit.SectionOrdinal);

                    if (at < 0)
                    {
                        continue;
                    }

                    if (!bySection.TryGetValue(at, out Dictionary<int, DxfRecovery.RecordEdit> map))
                    {
                        map = new Dictionary<int, DxfRecovery.RecordEdit>();
                        bySection.Add(at, map);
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
                            applied.Add(edit);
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

            return edits.FindAll(e => !applied.Contains(e));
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
            bool reactors = false;
            bool data = false;

            for (int i = 0; i < pairs.Count; i++)
            {
                data |= pairs[i].Code == 1001;

                if (
                    edit.LostData != null
                    && data
                    && pairs[i].Code == 1005
                    && edit.LostData.Contains(Text(record, pairs[i]).Trim())
                )
                {
                    b.Raw(record, pairs[i].Start, pairs[i].ValueStart);
                    b.Value("0");
                    b.Raw(record, pairs[i].ValueEnd, pairs[i].End);
                    continue;
                }

                if (edit.Pointers != null)
                {
                    int code = pairs[i].Code;

                    if (code == 102)
                    {
                        reactors = Text(record, pairs[i]).Trim() == "{ACAD_REACTORS";
                    }
                    else if (
                        (code == 360 || (code == 350 && record.Type == "DICTIONARY") || (code == 330 && reactors))
                        && TryHex(record.Bytes, pairs[i].ValueStart, pairs[i].ValueEnd, out ulong target)
                        && edit.Pointers.TryGetValue(target, out string pointed)
                    )
                    {
                        b.Raw(record, pairs[i].Start, pairs[i].ValueStart);
                        b.Value(pointed);
                        b.Raw(record, pairs[i].ValueEnd, pairs[i].End);
                        continue;
                    }
                }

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

        /// <summary>
        /// Writes an INSERT (with the attributes and end it holds) anew as a TEXT in its place, as AutoCAD's AUDIT puts a text where
        /// it deletes the INSERT of a block that comes round to itself: the handle, owner, layer, colour, linetype, linetype scale
        /// and lineweight kept, the text standing as the file reads it from then on.
        /// </summary>
        internal void WriteAsText(DxfItem item, DxfText text)
        {
            SetShape(item, null, Written(text, 0, 0.0, "value", out _));
            item.ReplaceWrapper(null);
        }
    }
}
