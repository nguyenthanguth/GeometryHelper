using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        private SortedDictionary<string, DxfFileBlock> _blockIndex;

        #region Records of tables taken out and renamed

        /// <summary>
        /// The records of a section as they stand, between its SECTION and its ENDSEC: those of the file and those put in since,
        /// which stand in the place of the ENDSEC, before it, where what is added at the end of the section is put.
        /// </summary>
        private List<Rec> Inside(Section section)
        {
            List<Rec> records = Current(section.First + 1, section.Last);
            List<Piece> last = _slots?[section.Last];

            for (int p = 0; last != null && p < last.Count - 1; p++)
            {
                records.AddRange(last[p].Records);
            }

            return records;
        }

        /// <summary>
        /// A token that is another object each time the layer records change (a layer added, erased, renamed or given another
        /// look) and the same until then: the file reads its layers again on exactly those changes, so a list made of the layer
        /// table, as the layers by name, is good for as long as the token is the one it was made under.
        /// </summary>
        internal object LayersToken => _layers;

        private HashSet<string> _layersDrawnOn;
        private int _layersDrawnOnAt = -1;

        /// <summary>
        /// The layers an entity is on, letters of either case the same: the 8 of every record of model space, paper space and
        /// the blocks, vertices and attributes among them; worked out in one walk and kept until the records next change.
        /// </summary>
        internal HashSet<string> LayersDrawnOn()
        {
            if (_layersDrawnOn != null && _layersDrawnOnAt == _editCount)
            {
                return _layersDrawnOn;
            }

            var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Section section in _sections)
            {
                if (section.Name != "ENTITIES" && section.Name != "BLOCKS")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    var walk = new GroupWalk(record);
                    bool braced = false;

                    while (walk.Next(out int code, out int start, out int end) && code != 1001)
                    {
                        if (code == 102)
                        {
                            braced = StartsWithBrace(record, start, end);
                        }
                        else if (code == 8 && !braced)
                        {
                            layers.Add(DxfReader.NameOf(Text(record, start, end)));
                        }
                    }
                }
            }

            AddLayersOfUnreadEntities(layers);
            _layersDrawnOn = layers;
            _layersDrawnOnAt = _editCount;
            return layers;
        }

        // The entities kept as a DWG held them are on their layers too. What else they name, as a layer in extended data, puts
        // nothing on a layer: AutoCAD's LAYDEL deletes such a layer.
        private void AddLayersOfUnreadEntities(HashSet<string> layers)
        {
            if (RawObjects == null)
            {
                return;
            }

            HashSet<ulong> on = UnreadEntityLayers();

            foreach (Rec record in TableRecords("LAYER"))
            {
                if (HandleOf(record, out ulong handle) && on.Contains(handle))
                {
                    layers.Add(DxfReader.NameOf(Record(record).Text(2) ?? string.Empty));
                }
            }
        }

        /// <summary>Goes through the records of a section as <see cref="Inside"/> gives them, rewriting or taking out each as asked.</summary>
        private void VisitInside(Section section, Rewrite rewrite)
        {
            Visit(section.First + 1, section.Last, rewrite);
            VisitAppended(section, rewrite);
        }

        // Goes through the records put at the end of a section, before the record that ends it.
        private void VisitAppended(Section section, Rewrite rewrite)
        {
            EndBulkPlace();
            List<Piece> last = _slots?[section.Last];

            for (int p = 0; last != null && p < last.Count - 1; p++)
            {
                Piece piece = last[p];

                for (int k = 0; k < piece.Records.Count; k++)
                {
                    if (!rewrite(piece.Records[k], out Rec? now))
                    {
                        continue;
                    }

                    if (KeepsTableNames && section.Name == "TABLES")
                    {
                        TableWritten(piece.Records[k], now);
                    }

                    if (piece.Records[k].Type == "CLASS")
                    {
                        ClassWritten();
                    }

                    if (section.Name == "TABLES" || section.Name == "OBJECTS")
                    {
                        _objects = null;
                    }

                    if (_insertNames != null && now.HasValue)
                    {
                        InsertsWritten(now.Value);
                    }

                    if (_usage != null)
                    {
                        CountUsage(_usage, piece.Records[k], -1);

                        if (now.HasValue)
                        {
                            CountUsage(_usage, now.Value, 1);
                        }
                    }

                    if (now.HasValue)
                    {
                        piece.Records[k] = now.Value;
                    }
                    else
                    {
                        piece.Records.RemoveAt(k);
                        k--;
                    }
                }
            }

            _editCount++;
        }

        /// <summary>The TABLE record of a table and its ENDTAB, as indices of the file; false where the file has no such table.</summary>
        private bool TableBounds(string table, out int head, out int end)
        {
            head = -1;
            end = -1;

            foreach (Section section in _sections)
            {
                for (int i = section.First + 1; section.Name == "TABLES" && i < section.Last && end < 0; i++)
                {
                    if (
                        head < 0
                        && _types[i] == "TABLE"
                        && string.Equals(
                            DxfReader.NameOf(Record(Original(i)).Text(2) ?? string.Empty),
                            table,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        head = i;
                    }
                    else if (head >= 0 && _types[i] == "ENDTAB")
                    {
                        end = i;
                    }
                }
            }

            return end >= 0;
        }

        /// <summary>
        /// Whether a table has its own ENDTAB, so that a record can be added to it: false where the file has no such table,
        /// and where a damaged file leaves it open, up to the next table or the end of the section.
        /// </summary>
        internal bool IsTableClosed(string table) =>
            TableBounds(table, out int head, out int end)
            && Array.FindIndex(_types, head + 1, end - head - 1, type => type == "TABLE") < 0;

        /// <summary>
        /// Takes a record of a table out, as AutoCAD erases one: its record put out, its handle not given again and what it owned
        /// removed with it on saving, the table's count lowered by one, and the table's list and what is read of it read again.
        /// </summary>
        internal void RemoveTableRecord(DxfItem item, string table)
        {
            // A layer taken out of its table changes none of the entities, so the layers they are on stay as worked out.
            bool drawnOnKept = table == "LAYER" && _layersDrawnOn != null && _layersDrawnOnAt == _editCount;
            RemoveRecord(item);

            if (TableBounds(table, out int head, out _))
            {
                Rec header = Current(head, head + 1)[0];
                int count = FirstWhole(header, PairsOf(header), 70);

                if (
                    WithGroup(
                        header,
                        70,
                        Math.Max(0, count - 1).ToString(CultureInfo.InvariantCulture),
                        false,
                        out Rec counted
                    )
                )
                {
                    Put(head, new List<Piece> { new Piece(new List<Rec> { counted }) });
                }
            }

            if (_tableItems != null && _tableItems.TryGetValue(table, out List<DxfItem> items))
            {
                items.Remove(item);
            }

            if (_added != null && _added.TryGetValue(table, out List<DxfItem> added))
            {
                added.Remove(item);
            }

            if (table == "LAYER")
            {
                _layers = NewLayers();
                _layerNames = null;

                if (drawnOnKept)
                {
                    _layersDrawnOnAt = _editCount;
                }
            }
            else if (table == "LTYPE")
            {
                _linetypes = null;
            }
        }

        /// <summary>
        /// Writes a new name into every group that names something by its old name, letters of either case the same: in the
        /// records of the sections given, each group outside the groups of the applications and before the extended data that
        /// the test says names it, and each group of extended data of a code given (1003 for a layer); and, asked for a block, the
        /// name of an arrow an override of a dimension gives by name, as one of R12 gives it (<c>1070 5</c>, <c>6</c> or
        /// <c>7</c>, then <c>1000</c> the name, in ACAD's DSTYLE); every record not about it keeping its bytes. What is read of
        /// the entities is read again. The number of records written anew.
        /// </summary>
        internal int Rename(
            ICollection<string> sections,
            Func<string, int, bool> names,
            int dataCode,
            string from,
            string to,
            bool arrows = false
        ) =>
            Rename(
                sections,
                names,
                dataCode,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { from, to } },
                arrows
            );

        /// <summary>
        /// Writes new names in one walk of the file, as the <c>Rename</c> of one name writes one: each group that names one of
        /// the old names, letters of either case the same, given the new name the map gives it.
        /// Where <c>types</c> is given and no code of extended data is, a record of a type it is false of is passed over
        /// without being taken apart, but for one with the overrides of a dimension.
        /// </summary>
        internal int Rename(
            ICollection<string> sections,
            Func<string, int, bool> names,
            int dataCode,
            IDictionary<string, string> renamed,
            bool arrows = false,
            Func<string, bool> types = null
        )
        {
            int written = 0;

            foreach (Section section in _sections)
            {
                if (!sections.Contains(section.Name))
                {
                    continue;
                }

                // The overrides of the dimensions of model space, paper space and the blocks, as NamesArrowInOverrides reads them.
                bool dimensions = arrows && (section.Name == "ENTITIES" || section.Name == "BLOCKS");

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;

                    if (
                        types != null
                        && !types(record.Type)
                        && !(dimensions && Holds(record.Bytes, record.Start, record.End, "DSTYLE"))
                    )
                    {
                        return false;
                    }

                    List<Pair> pairs = PairsOf(record);
                    int data = DataAt(record, pairs);
                    bool braced = false;
                    bool changed = false;
                    bool overrides = false;
                    var b = new Builder(this);

                    for (int i = 0; i < pairs.Count; i++)
                    {
                        Pair pair = pairs[i];
                        string to;
                        overrides = dimensions && i >= data && DimensionOverrides(record, pairs, i, overrides);

                        if (i > 0 && pair.Code == 102)
                        {
                            braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                        }
                        else if (
                            (
                                i > 0
                                && (
                                    (i < data && !braced && names(record.Type, pair.Code))
                                    || (i >= data && pair.Code == dataCode)
                                )
                                && renamed.TryGetValue(DxfReader.NameOf(Text(record, pair)), out to)
                            )
                            || (
                                overrides
                                && OverrideArrow(record, pairs, i) is string arrow
                                && renamed.TryGetValue(arrow, out to)
                            )
                        )
                        {
                            b.Raw(record, pair.Start, pair.ValueStart);
                            b.Value(to);
                            b.Raw(record, pair.ValueEnd, pair.End);
                            changed = true;
                            continue;
                        }

                        b.Raw(record, pair);
                    }

                    if (!changed)
                    {
                        return false;
                    }

                    now = b.Done(record.Type);
                    written++;
                    return true;
                });
            }

            if (written > 0)
            {
                ForgetReadings();
                Edited();
            }

            // The names of the tables are read again, whatever was renamed, so that the old name is no longer found.
            _layers = NewLayers();
            _layerNames = null;
            _linetypes = null;
            return written;
        }

        /// <summary>
        /// The text style of a TEXT, MTEXT, ATTRIB or ATTDEF of a DXF that names none (no group 7): the first record of the
        /// STYLE table, those of shape files left out, as AutoCAD 2021 reads one; Standard where the table has none.
        /// </summary>
        internal string FirstTextStyle()
        {
            foreach (DxfItem style in TableItems("STYLE"))
            {
                string name = DxfReader.NameOf(ValueOf(style, 2) ?? string.Empty);

                if (name.Length > 0)
                {
                    return name;
                }
            }

            return "Standard";
        }

        /// <summary>
        /// Writes a text style name (group 7) into each TEXT, MTEXT, ATTDEF and ATTRIB that has none, and into the MTEXT an
        /// attribute of several lines holds embedded: what named a style by naming nothing, as Standard when it is renamed, and
        /// the first style of a drawing read where that is not Standard.
        /// </summary>
        /// <param name="name">The style.</param>
        internal void NameUnnamedStyles(string name)
        {
            foreach (Section section in _sections)
            {
                if (section.Name != "ENTITIES" && section.Name != "BLOCKS")
                {
                    continue;
                }

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;

                    if (!IsText(record.Type))
                    {
                        return false;
                    }

                    List<Pair> pairs = PairsOf(record);
                    int data = DataAt(record, pairs);

                    // The places a group 7 goes after: the words (1) of the record, and of the MTEXT embedded past its 101.
                    var after = new List<int>();
                    int words = -1;
                    bool named = false;

                    for (int i = 1; i <= data; i++)
                    {
                        if (i == data || pairs[i].Code == 101)
                        {
                            if (!named && words >= 0)
                            {
                                after.Add(words);
                            }

                            words = -1;
                            named = false;
                        }
                        else if (pairs[i].Code == 1)
                        {
                            words = i;
                        }
                        else if (pairs[i].Code == 7)
                        {
                            named = true;
                        }
                    }

                    if (after.Count == 0)
                    {
                        return false;
                    }

                    var b = new Builder(this);

                    for (int i = 0; i < pairs.Count; i++)
                    {
                        b.Raw(record, pairs[i]);

                        if (after.Contains(i))
                        {
                            b.Group(7, name);
                        }
                    }

                    now = b.Done(record.Type);
                    return true;
                });
            }

            ForgetReadings();
            Edited();
        }

        // Where a group 7 would go in each text of the file as read that names no style (Walk.Unnamed), until it is used.
        private List<int> _unnamedTexts;

        private static bool IsText(string type) =>
            type == "TEXT" || type == "MTEXT" || type == "ATTDEF" || type == "ATTRIB";

        // The bytes of the file as it was read, where the first text style was written into its texts that name none
        // (NameFirstStyle): where each record began in them and in the bytes made, and that style. Null where none was.
        private byte[] _readBytes;
        private int[] _readStarts;
        private int _readLength;
        private byte[] _namedBytes;
        private int[] _namedStarts;
        private string _asReadStyle;

        /// <summary>
        /// Writes the first text style of a drawing just read (group 7) into each TEXT, MTEXT, ATTDEF and ATTRIB that names
        /// none, as <see cref="NameUnnamedStyles"/> does, but into a second buffer of the whole file, at the places the walk
        /// found: record by record, 50 000 texts made the opening, each save and each state some 100 ms longer. The bytes read
        /// are kept, and saved where nothing has changed them (<see cref="AsRead"/>). Call it before anything is written.
        /// </summary>
        /// <param name="name">The style.</param>
        internal void NameFirstStyle(string name)
        {
            var group = new Builder(this);
            group.Group(7, name);
            byte[] named = group.ToArray();

            List<int> after = _unnamedTexts;
            _unnamedTexts = null;

            // Null where the walk did not take the first style to be this one: written record by record.
            if (after == null)
            {
                NameUnnamedStyles(name);
                return;
            }

            if (after.Count > 0)
            {
                var bytes = new byte[_length + after.Count * named.Length];
                int from = 0;
                int at = 0;

                foreach (int offset in after)
                {
                    Buffer.BlockCopy(_bytes, from, bytes, at, offset - from);
                    at += offset - from;
                    from = offset;
                    Buffer.BlockCopy(named, 0, bytes, at, named.Length);
                    at += named.Length;
                }

                Buffer.BlockCopy(_bytes, from, bytes, at, _length - from);
                var starts = new int[_starts.Length];

                // A group that goes in at the end of a record stands before the next one.
                for (int i = 0, before = 0; i < starts.Length; i++)
                {
                    while (before < after.Count && after[before] <= _starts[i])
                    {
                        before++;
                    }

                    starts[i] = _starts[i] + before * named.Length;
                }

                _readBytes = _bytes;
                _readStarts = _starts;
                _readLength = _length;
                _namedBytes = bytes;
                _namedStarts = starts;
                _asReadStyle = name;
                _bytes = bytes;
                _starts = starts;
                _length = bytes.Length;
            }

            ForgetReadings();
            Edited();
        }

        /// <summary>
        /// The file to write this one from: itself, or, where the first text style was only written into its texts that name
        /// none (<see cref="NameFirstStyle"/>) and is the first still, a view of it over the bytes it was read from, so that
        /// what is not edited is saved as it was. A first style that is another by now is written, as the records then say what
        /// a file without the name would not. The file itself is not touched: another thread may read it while it is written.
        /// </summary>
        internal DxfFile AsRead()
        {
            if (
                _readBytes == null
                || !string.Equals(FirstTextStyle(), _asReadStyle, StringComparison.OrdinalIgnoreCase)
            )
            {
                return this;
            }

            FlushToWrite();
            EndBulkPlace();
            var view = (DxfFile)MemberwiseClone();
            view._bytes = _readBytes;
            view._starts = _readStarts;
            view._length = _readLength;
            view._readBytes = null;
            List<Piece>[] slots = null;

            // A record put among others as it stood, its neighbour having been written, is as read too: its place in the view
            // holds a piece of its own with the record as read.
            for (int i = 0; _slots != null && i < _slots.Length; i++)
            {
                for (int p = 0; _slots[i] != null && p < _slots[i].Count; p++)
                {
                    List<Rec> standing = _slots[i][p].Records;
                    List<Rec> read = null;

                    for (int r = 0; r < standing.Count; r++)
                    {
                        if (TryAsRead(standing[r], out Rec was))
                        {
                            read = read ?? new List<Rec>(standing);
                            read[r] = was;
                        }
                    }

                    if (read == null)
                    {
                        continue;
                    }

                    slots = slots ?? (List<Piece>[])_slots.Clone();

                    if (slots[i] == _slots[i])
                    {
                        slots[i] = new List<Piece>(_slots[i]);
                    }

                    slots[i][p] = new Piece(read);
                }
            }

            view._slots = slots ?? _slots;
            return view;
        }

        // A whole record of the bytes the style was written into, as it stands in the bytes read.
        private bool TryAsRead(Rec record, out Rec was)
        {
            was = default;

            if (!ReferenceEquals(record.Bytes, _namedBytes))
            {
                return false;
            }

            int i = Array.BinarySearch(_namedStarts, record.Start);
            int end = i >= 0 && i + 1 < _namedStarts.Length ? _namedStarts[i + 1] : _namedBytes.Length;

            if (i < 0 || record.End != end)
            {
                return false;
            }

            int readEnd = i + 1 < _readStarts.Length ? _readStarts[i + 1] : _readLength;
            was = new Rec(_readBytes, _readStarts[i], readEnd, record.Type);
            return true;
        }

        // What the records of the file use, counted, as the erasing of a block asks of every record: read in one walk of the file
        // when a block is first erased, and kept from then on, each record put into the file counted on and each taken out
        // counted off; null again once a record is rewritten in its place, or the code page changes, to be read again.
        private Usage _usage;

        /// <summary>
        /// What the records of a file use, as <see cref="Names"/>, <see cref="NamesArrowInOverrides"/> and <see cref="PointedAt"/>
        /// read them, counted over every section: the names INSERTs, dimensions and tables draw by (2), the names dimension
        /// styles (5 to 7) and the overrides of dimensions give as arrows, and the handles pointers point at. A name or a handle
        /// not among them is used by no record, as each of them would find; one among them may be.
        /// </summary>
        internal sealed class Usage
        {
            /// <summary>The names an INSERT, a dimension or a table draws by, letters of either case the same.</summary>
            internal Dictionary<string, int> Drawn { get; } =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            /// <summary>The names a dimension style or the override of a dimension gives as an arrow, letters of either case the same.</summary>
            internal Dictionary<string, int> Arrows { get; } =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            /// <summary>The handles pointed at.</summary>
            internal Dictionary<ulong, int> Pointed { get; } = new Dictionary<ulong, int>();

            /// <summary>Whether a record may draw by a block of the name, as <see cref="Names"/> finds one for a block's erasing; false where none does.</summary>
            internal bool MayDraw(string name) => Drawn.ContainsKey(name);

            /// <summary>Whether a record may give a block of the name as an arrow, as a dimension style's 5 to 7 or an override does; false where none does.</summary>
            internal bool MayBeArrow(string name) => Arrows.ContainsKey(name);

            /// <summary>Whether a record may point at a handle, as <see cref="PointedAt"/> finds one; false where none does.</summary>
            internal bool MayPointAt(string handle) =>
                !TryHex(handle.Trim(), out ulong wanted) || Pointed.ContainsKey(wanted);

            /// <summary>Counts a use on, or off.</summary>
            internal static void Count<T>(Dictionary<T, int> uses, T key, int by)
            {
                uses.TryGetValue(key, out int count);
                count += by;

                if (count > 0)
                {
                    uses[key] = count;
                }
                else
                {
                    uses.Remove(key);
                }
            }
        }

        /// <summary>What the records of the file use, as <see cref="Usage"/> says: read in one walk of the file where it is not known.</summary>
        internal Usage UsageOfRecords()
        {
            if (_usage == null)
            {
                var usage = new Usage();

                foreach (Rec record in Current(0, _starts.Length))
                {
                    CountUsage(usage, record, 1);
                }

                _usage = usage;
            }

            return _usage;
        }

        /// <summary>
        /// The names the records draw by, as <see cref="Usage.Drawn"/> counts them: that of <see cref="UsageOfRecords"/> where
        /// it is known, else counted of the records that draw blocks alone and not kept.
        /// </summary>
        internal Dictionary<string, int> DrawnNames()
        {
            if (_usage != null)
            {
                return _usage.Drawn;
            }

            var usage = new Usage();

            foreach (Rec record in Current(0, _starts.Length))
            {
                if (DxfBlockTableRecord.NamesBlockEntity(record.Type))
                {
                    CountUsage(usage, record, 1);
                }
            }

            return usage.Drawn;
        }

        /// <summary>Counts what records put into the file use, where what is used is known.</summary>
        private void UsagePut(List<Rec> records)
        {
            foreach (Rec record in records)
            {
                CountUsage(_usage, record, 1);
            }
        }

        /// <summary>Counts off what records taken out of the file used, where what is used is known.</summary>
        private void UsageGone(List<Rec> records)
        {
            foreach (Rec record in records)
            {
                CountUsage(_usage, record, -1);
            }
        }

        /// <summary>Forgets what the records use, a record being rewritten in its place, to be read again when next asked for.</summary>
        private void UsageChanged() => _usage = null;

        /// <summary>
        /// Counts what a record uses on or off, as <see cref="Names"/> reads it for the erasing of a block (the own groups before
        /// the extended data, outside the groups of the applications: an INSERT's, a dimension's or a table's 2, a dimension
        /// style's 5 to 7), as <see cref="NamesArrowInOverrides"/> reads its extended data and as <see cref="PointedAt"/> reads
        /// its pointers.
        /// </summary>
        private void CountUsage(Usage usage, Rec record, int by)
        {
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            bool drawing = DxfBlockTableRecord.NamesBlockEntity(record.Type);
            bool styled = record.Type == "DIMSTYLE";
            bool braced = false;

            for (int i = 1; (drawing || styled) && i < data; i++)
            {
                int code = pairs[i].Code;

                if (code == 102)
                {
                    braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && ((drawing && code == 2) || (styled && code >= 5 && code <= 7)))
                {
                    Usage.Count(drawing ? usage.Drawn : usage.Arrows, DxfReader.NameOf(Text(record, pairs[i])), by);
                }
            }

            bool overrides = false;

            for (int i = data; i < pairs.Count; i++)
            {
                overrides = DimensionOverrides(record, pairs, i, overrides);
                string arrow = overrides ? OverrideArrow(record, pairs, i) : null;

                if (arrow != null)
                {
                    Usage.Count(usage.Arrows, arrow, by);
                }
            }

            braced = false;
            bool owner = false;

            for (int i = 1; i < pairs.Count; i++)
            {
                Pair pair = pairs[i];

                if (pair.Code == 102)
                {
                    braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (braced)
                {
                    continue;
                }

                if (pair.Code == 330 && !owner)
                {
                    owner = true;
                    continue;
                }

                bool pointer =
                    (pair.Code >= 320 && pair.Code <= 369)
                    || (pair.Code >= 390 && pair.Code <= 399)
                    || pair.Code == 480
                    || pair.Code == 481
                    || pair.Code == 1005;

                if (pointer && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong value))
                {
                    Usage.Count(usage.Pointed, value, by);
                }
            }
        }

        /// <summary>
        /// Whether a group of the records of the sections given names something by a name, letters of either case the same, as
        /// <see cref="Rename(ICollection{string}, Func{string, int, bool}, int, string, string, bool)"/> finds one.
        /// </summary>
        internal bool Names(ICollection<string> sections, Func<string, int, bool> names, string name) =>
            NamesAmong(sections, names, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name }).Count > 0;

        /// <summary>
        /// Which of the names given a group of the records of the sections given names, as <see cref="Names"/> finds one, in one
        /// walk of the file for them all; it stops as soon as every one is found.
        /// </summary>
        /// <param name="sections">The sections whose records are read.</param>
        /// <param name="names">Whether a group of a record of a type names something by its name.</param>
        /// <param name="wanted">The names, letters of either case the same.</param>
        /// <returns>The names found, letters of either case the same, as the file spells them.</returns>
        internal HashSet<string> NamesAmong(
            ICollection<string> sections,
            Func<string, int, bool> names,
            HashSet<string> wanted
        )
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (wanted.Count == 0)
            {
                return found;
            }

            foreach (Section section in _sections)
            {
                if (!sections.Contains(section.Name))
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    List<Pair> pairs = PairsOf(record);
                    int data = DataAt(record, pairs);
                    bool braced = false;

                    for (int i = 1; i < data; i++)
                    {
                        if (pairs[i].Code == 102)
                        {
                            braced = Text(record, pairs[i]).Trim().StartsWith("{", StringComparison.Ordinal);
                        }
                        else if (!braced && names(record.Type, pairs[i].Code))
                        {
                            string read = DxfReader.NameOf(Text(record, pairs[i]));

                            if (wanted.Contains(read) && found.Add(read) && found.Count == wanted.Count)
                            {
                                return found;
                            }
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Whether a record of the file points at a handle by a pointer (320 to 369, 390 to 399, 480, 481, or 1005 of extended
        /// data), its owner (the first 330) and the lists of reactors aside, which the removal of what they point at sees to.
        /// </summary>
        internal bool PointedAt(string handle) =>
            handle != null
            && TryHex(handle.Trim(), out ulong wanted)
            && wanted != 0
            && (NamedByUnread(wanted) && UnreadUses().Contains(wanted) || PointedAtByRecords(wanted));

        /// <summary>As <see cref="PointedAt"/>, but by the records of the file alone, what is kept of a DWG left out.</summary>
        internal bool PointedAtByRecords(string handle) =>
            handle != null && TryHex(handle.Trim(), out ulong wanted) && wanted != 0 && PointedAtByRecords(wanted);

        private bool PointedAtByRecords(ulong wanted) => PointedAtAny(new HashSet<ulong> { wanted }).Count > 0;

        /// <summary>
        /// Which of the handles given a record of the file points at, as <see cref="PointedAt"/> finds each, in one reading of the
        /// file for them all.
        /// </summary>
        /// <param name="handles">The handles; a null one, or one that is not hexadecimal or is 0, is not pointed at.</param>
        /// <returns>The handles of those given that are pointed at, as they were given.</returns>
        internal HashSet<string> PointedAtHandles(IEnumerable<string> handles)
        {
            var wanted = new Dictionary<ulong, List<string>>();

            foreach (string handle in handles)
            {
                if (handle != null && TryHex(handle.Trim(), out ulong key) && key != 0)
                {
                    if (!wanted.TryGetValue(key, out List<string> given))
                    {
                        wanted.Add(key, given = new List<string>());
                    }

                    given.Add(handle);
                }
            }

            var pointed = new HashSet<string>(StringComparer.Ordinal);

            foreach (ulong key in PointedAtAny(new HashSet<ulong>(wanted.Keys)))
            {
                pointed.UnionWith(wanted[key]);
            }

            return pointed;
        }

        /// <summary>
        /// Which of the handles given a record of the file points at, as <see cref="PointedAt"/> finds it, in one reading of the
        /// file for them all; it stops as soon as every one is found.
        /// </summary>
        /// <param name="wanted">The handles, each a number above 0.</param>
        /// <returns>The handles of those given that are pointed at.</returns>
        internal HashSet<ulong> PointedAtAny(HashSet<ulong> wanted)
        {
            var found = new HashSet<ulong>();

            if (wanted.Count == 0)
            {
                return found;
            }

            HashSet<ulong> layerStates = LayerStateRecords();

            foreach (Section section in _sections)
            {
                if (section.Name == "HEADER")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    List<Pair> pairs = PairsOf(record);
                    bool braced = false;
                    bool owner = false;
                    bool layerState =
                        layerStates != null
                        && record.Type == "XRECORD"
                        && HandleOf(record, out ulong recHandle)
                        && layerStates.Contains(recHandle);

                    for (int i = 1; i < pairs.Count; i++)
                    {
                        Pair pair = pairs[i];

                        if (pair.Code == 102)
                        {
                            braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                            continue;
                        }

                        if (braced)
                        {
                            continue;
                        }

                        if (pair.Code == 330 && !owner)
                        {
                            owner = true;
                            continue;
                        }

                        bool soft = (pair.Code >= 320 && pair.Code <= 339) || (pair.Code >= 350 && pair.Code <= 359);
                        bool pointer = (!layerState && soft) || IsHard(pair.Code) || pair.Code == 1005;

                        if (
                            pointer
                            && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong value)
                            && wanted.Contains(value)
                            && found.Add(value)
                            && found.Count == wanted.Count
                        )
                        {
                            return found;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Which of the handles given a record of the file points at, by a pointer as <see cref="PointedAt"/> finds one, its owner
        /// and its reactors aside, and which a FIELD names as one of its own (360, in <paramref name="named"/>); the records of
        /// the handles to leave aside, and those of the types to leave aside, not read.
        /// One reading of the file for them all, so that the fields of a table of 16 000 cells are judged in one pass. The groups
        /// of a record are read one at a time, none kept, and a record whose bytes hold the digits of none of the handles, in any
        /// case, or as the whole of a value line for a handle of digits alone (<see cref="HexNeedle"/>), is not read at all, which
        /// spares a table's megabytes of bytes their groups.
        /// </summary>
        /// <returns>The handles pointed at, of those given, as they were given, each with the handle of the first record of the
        /// file that points at it (empty for one of no handle).</returns>
        internal Dictionary<string, string> PointedAmong(
            IEnumerable<string> handles,
            IEnumerable<string> recordsAside,
            ICollection<string> typesAside,
            out Dictionary<string, string> named
        )
        {
            named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var wanted = new Dictionary<ulong, string>();
            var leftAside = new HashSet<ulong>();
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string handle in handles)
            {
                if (handle != null && TryHex(handle.Trim(), out ulong key) && key != 0 && !wanted.ContainsKey(key))
                {
                    wanted.Add(key, handle);
                }
            }

            foreach (string handle in recordsAside)
            {
                if (handle != null && TryHex(handle.Trim(), out ulong key))
                {
                    leftAside.Add(key);
                }
            }

            if (wanted.Count == 0)
            {
                return found;
            }

            _wholeReadings++;
            List<HexNeedle> needles = HexNeedle.Of(wanted.Keys);

            foreach (Section section in _sections)
            {
                if (section.Name == "HEADER")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    if (typesAside.Contains(record.Type) || (needles != null && !HexNeedle.MayHold(record, needles)))
                    {
                        continue;
                    }

                    // The groups one at a time, none kept: a record of megabytes (a table's) is not made into a list of its groups
                    // for each reading of the file.
                    _recordsWalked++;
                    bool handled = HandleOf(record, out ulong own);

                    if (handled && leftAside.Contains(own))
                    {
                        continue;
                    }

                    string holder = null;
                    var walk = new PairWalk(record);
                    walk.Next(out _);
                    bool braced = false;
                    bool owner = false;

                    while (walk.Next(out Pair pair))
                    {
                        if (pair.Code == 102)
                        {
                            braced = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal);
                            continue;
                        }

                        if (braced)
                        {
                            continue;
                        }

                        if (pair.Code == 330 && !owner)
                        {
                            owner = true;
                            continue;
                        }

                        bool pointer =
                            (pair.Code >= 320 && pair.Code <= 369)
                            || (pair.Code >= 390 && pair.Code <= 399)
                            || pair.Code == 480
                            || pair.Code == 481
                            || pair.Code == 1005;

                        if (
                            pointer
                            && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong value)
                            && wanted.TryGetValue(value, out string given)
                            && !found.ContainsKey(given)
                        )
                        {
                            holder = holder
                                ?? (handled ? own.ToString("X", CultureInfo.InvariantCulture) : string.Empty);
                            found.Add(given, holder);
                        }

                        // The first FIELD that names it as one of its own fields (360), which can own it.
                        if (
                            pointer
                            && pair.Code == 360
                            && handled
                            && record.Type == "FIELD"
                            && TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong child)
                            && wanted.TryGetValue(child, out string owned)
                            && !named.ContainsKey(owned)
                        )
                        {
                            holder = holder ?? own.ToString("X", CultureInfo.InvariantCulture);
                            named.Add(owned, holder);
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// The hexadecimal digits of a handle looked for, to tell a record that cannot point at it from one that may, without
        /// reading its groups: a pointer is a value of hexadecimal digits (<see cref="TryHex(byte[], int, int, out ulong)"/>, any
        /// case, zeros before), so a record whose bytes hold the digits of the handle in no case is not read. Searched from the
        /// digit of a letter, in both of its cases, which the text of a table's records holds rarely, a digit being everywhere.
        /// A handle of digits alone has no such digit, and is searched for as the whole of a value line: its digits with nothing
        /// but zeros, spaces and tabs before them on the line and nothing but spaces, tabs and the end of the line after them,
        /// which a number holding the same digits (<c>190.5</c>, <c>1190</c>) does not make.
        /// </summary>
        private sealed class HexNeedle
        {
            // The letters of a handle in the order they are looked for by: those the markers of a table (CELL, TABLE, ACVALUE,
            // CONTENT) hold least come first.
            private const string Rarest = "FBDCAE";

            // The handles of digits alone are each searched for by a pass over the bytes of a record: no more than a few of them,
            // and none of fewer than three digits (a digit of one is in a tenth of the bytes), are, the records being read as they
            // are for any other.
            private const int MostPlain = 4;
            private const int FewestPlain = 3;

            private readonly byte[] _digits;
            private readonly int _anchor;

            // How far each byte moves the window of the search of a handle of digits alone (Horspool); null for a handle with a letter.
            private readonly int[] _shift;

            private HexNeedle(byte[] digits, int anchor, int[] shift)
            {
                _digits = digits;
                _anchor = anchor;
                _shift = shift;
            }

            /// <summary>The needles of the handles given; null where a record cannot be told from its bytes by them: a handle of one or two digits, all of them digits, or more than a few of digits alone.</summary>
            internal static List<HexNeedle> Of(IEnumerable<ulong> handles)
            {
                var needles = new List<HexNeedle>();
                int plain = 0;

                foreach (ulong handle in handles)
                {
                    byte[] digits = Encoding.ASCII.GetBytes(handle.ToString("X", CultureInfo.InvariantCulture));
                    int anchor = -1;
                    int rank = int.MaxValue;

                    for (int i = 0; i < digits.Length; i++)
                    {
                        int at = Rarest.IndexOf((char)digits[i]);

                        if (at >= 0 && at < rank)
                        {
                            rank = at;
                            anchor = i;
                        }
                    }

                    if (anchor < 0)
                    {
                        if (digits.Length < FewestPlain || ++plain > MostPlain)
                        {
                            return null;
                        }

                        var shift = new int[256];

                        for (int c = 0; c < shift.Length; c++)
                        {
                            shift[c] = digits.Length;
                        }

                        for (int i = 0; i < digits.Length - 1; i++)
                        {
                            shift[digits[i]] = digits.Length - 1 - i;
                        }

                        needles.Add(new HexNeedle(digits, -1, shift));
                        continue;
                    }

                    needles.Add(new HexNeedle(digits, anchor, null));
                }

                return needles;
            }

            /// <summary>Whether the bytes of a record hold the digits of one of the handles, in any case.</summary>
            internal static bool MayHold(Rec record, List<HexNeedle> needles)
            {
                foreach (HexNeedle needle in needles)
                {
                    if (needle._shift != null)
                    {
                        if (needle.HoldsLine(record))
                        {
                            return true;
                        }

                        continue;
                    }

                    byte upper = needle._digits[needle._anchor];

                    if (needle.Holds(record, upper) || needle.Holds(record, (byte)(upper | 0x20)))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>Whether a record holds the digits of a handle of digits alone as the whole of a value line: zeros, spaces and tabs before it, spaces and tabs after it, as a value of a pointer is read.</summary>
            private bool HoldsLine(Rec record)
            {
                byte[] bytes = record.Bytes;
                int length = _digits.Length;
                byte last = _digits[length - 1];
                int at = record.Start + length - 1;

                while (at < record.End)
                {
                    byte b = bytes[at];

                    if (b == last)
                    {
                        int start = at - length + 1;
                        int i = 0;

                        while (i < length - 1 && bytes[start + i] == _digits[i])
                        {
                            i++;
                        }

                        if (i == length - 1)
                        {
                            byte before = start > record.Start ? bytes[start - 1] : (byte)'\n';
                            byte after = at + 1 < record.End ? bytes[at + 1] : (byte)'\n';

                            if (
                                (
                                    before == (byte)'0'
                                    || before == (byte)' '
                                    || before == (byte)'\t'
                                    || before == (byte)'\n'
                                )
                                && (
                                    after == (byte)' '
                                    || after == (byte)'\t'
                                    || after == (byte)'\r'
                                    || after == (byte)'\n'
                                )
                            )
                            {
                                return true;
                            }
                        }
                    }

                    at += _shift[b];
                }

                return false;
            }

            private bool Holds(Rec record, byte anchor)
            {
                byte[] bytes = record.Bytes;
                int at = record.Start;

                while (at < record.End)
                {
                    int hit = Array.IndexOf(bytes, anchor, at, record.End - at);

                    if (hit < 0)
                    {
                        return false;
                    }

                    int start = hit - _anchor;

                    if (start >= record.Start && start + _digits.Length <= record.End)
                    {
                        int i = 0;

                        while (i < _digits.Length && IsHex(bytes[start + i], _digits[i]))
                        {
                            i++;
                        }

                        if (i == _digits.Length)
                        {
                            return true;
                        }
                    }

                    at = hit + 1;
                }

                return false;
            }

            // One byte of the text and one of the digits looked for, the same digit in either case.
            private static bool IsHex(byte text, byte digit) =>
                text == digit || (digit >= 'A' && text == (digit | 0x20));
        }

        /// <summary>
        /// What is read of the entities, their look and their shapes, read again from their records: after a change written into
        /// many records at once, as a layer renamed. Those of model space, paper space and every block, each block's own record
        /// among them, as far as they were read.
        /// </summary>
        private void ForgetReadings()
        {
            if (_drawing.IsValueCreated)
            {
                Forget(ModelSpace);
                Forget(PaperSpace);
            }

            if (_blockIndex != null)
            {
                foreach (DxfFileBlock block in _blockIndex.Values)
                {
                    block.Head.Changed(block.Head.Type);
                    Forget(block.Items);
                }
            }

            _layers = NewLayers();
            _layerNames = null;
            _linetypes = null;

            void Forget(DxfSpace space)
            {
                foreach (DxfItem item in space.Snapshot())
                {
                    item.Changed(item.Type);
                }
            }
        }

        /// <summary>
        /// Gives a block a new name in the file's list of blocks, its entities named as of it: its records are renamed by
        /// <see cref="Rename(ICollection{string}, Func{string, int, bool}, int, string, string, bool)"/>.
        /// </summary>
        internal void Renamed(DxfFileBlock block, string name)
        {
            if (_blockIndex != null && _blockIndex.TryGetValue(block.Name, out DxfFileBlock listed) && listed == block)
            {
                _blockIndex.Remove(block.Name);
                _blockIndex[name] = block;
            }

            _anonymousFrom?.Clear();
            _blocksFreed++;
            block.Name = name;

            foreach (DxfItem item in block.Items.Snapshot())
            {
                item.Block = name;
            }

            Edited();
        }

        /// <summary>
        /// Takes a block out of the file, as AutoCAD erases one: its BLOCK, its entities and its ENDBLK put out, each handle not
        /// given again and what they owned removed with them on saving; each item reads as it was, removed. Its BLOCK_RECORD is
        /// taken out by <see cref="RemoveTableRecord"/>.
        /// </summary>
        internal void RemoveBlock(DxfFileBlock block)
        {
            var items = new List<DxfItem>(block.Items.Snapshot()) { block.Head };
            var kept = new List<List<Rec>>(items.Count);

            foreach (DxfItem item in items)
            {
                kept.Add(RecordsOf(item));
            }

            if (block.Home != null)
            {
                EndBulkPlace();
                int from = block.Home.IndexOf(block.Head.Piece);
                int to = block.Home.IndexOf(block.EndPiece);

                for (int i = to; i >= from && from >= 0; i--)
                {
                    foreach (Rec record in block.Home[i].Records)
                    {
                        Retire(record);
                    }

                    if (_usage != null)
                    {
                        UsageGone(block.Home[i].Records);
                    }

                    // An entity of the block that is erased afterwards finds its piece gone already.
                    block.Home[i].Gone = true;
                    block.Home.RemoveAt(i);
                }
            }
            else
            {
                // A block with no ENDBLK ends at the record after its last entity, which is another's: what was appended to the
                // block stands before that record, and goes; the record stays.
                bool ended = _types[block.End] == "ENDBLK";

                foreach (Rec record in Current(block.Head.First, block.End + (ended ? 1 : 0)))
                {
                    Retire(record);
                }

                for (int i = block.Head.First; i < block.End; i++)
                {
                    Put(i, new List<Piece>());
                }

                List<Piece> last = _slots?[block.End];

                if (ended)
                {
                    Put(block.End, new List<Piece>());
                }
                else if (last != null)
                {
                    for (int i = last.Count - 2; i >= 0; i--)
                    {
                        last[i].Records.ForEach(Retire);

                        if (_usage != null)
                        {
                            UsageGone(last[i].Records);
                        }

                        last.RemoveAt(i);
                    }
                }
            }

            for (int i = 0; i < items.Count; i++)
            {
                items[i].Piece = new Piece(kept[i]);
                items[i].IsRemoved = true;
            }

            if (_blockIndex != null && _blockIndex.TryGetValue(block.Name, out DxfFileBlock listed) && listed == block)
            {
                _blockIndex.Remove(block.Name);
            }

            _anonymousFrom?.Clear();
            _blocksFreed++;
            Edited();
        }

        /// <summary>
        /// Moves an entity of the file into a space of it, as AutoCAD's <c>AssumeOwnershipOf</c>: its records taken out of where
        /// they are and put at the end of the space, its handles kept, its owner the space's from R13 on and its group 67 as the
        /// space has it. The item of the moved records, which the entity's object stands for from then on; the old one reads as
        /// it was, removed.
        /// </summary>
        internal DxfItem Move(DxfItem item, DxfSpace space)
        {
            Standing(item);
            List<Rec> records = RecordsOf(item);
            bool paper = space.Kind == DxfSpaceKind.Paper;
            bool sheet = InPaperSpace(space);
            string owner = Style.Markers ? OwnerOf(space) : null;
            string left = owner == null ? null : OwnerOf(item);
            string handle = item.Handle;
            var moved = new List<Rec>(records.Count);

            for (int r = 0; r < records.Count; r++)
            {
                Rec record = records[r];

                if (r == 0 && owner != null && WithGroup(record, 330, owner, false, out Rec owned, common: true))
                {
                    record = owned;
                }

                // A record that follows is in paper space as its entity is, as an appended one is written: given its 67 there,
                // and one it has taken out elsewhere.
                bool named = r == 0 || sheet || PairsOf(record).Exists(p => p.Code == 67);

                if (
                    named
                    && WithGroup(
                        record,
                        67,
                        sheet ? "1" : null,
                        true,
                        out Rec spaced,
                        common: BodyReusesLookCodes(record.Type)
                    )
                )
                {
                    record = spaced;
                }

                moved.Add(record);
            }

            if (item.First < 0)
            {
                EndBulkPlace();

                if (item.Home.Remove(item.Piece) && _usage != null)
                {
                    UsageGone(item.Piece.Records);
                }
            }
            else
            {
                for (int i = item.First; i < item.First + item.Count; i++)
                {
                    Put(i, new List<Piece>());
                }
            }

            item.Piece = new Piece(records);
            item.IsRemoved = true;
            item.Space?.Removed();
            _moved++;

            var piece = new Piece(moved);
            var to = new DxfItem(this, piece, moved[0].Type)
            {
                Home = Place(space, piece),
                IsPaper = paper,
                Block = space.Block?.Name,
            };
            TakeFollowers(item, to);
            space.Append(to);

            // Moved within its block, as a layout's viewports behind the viewport 1 put ahead of them, it keeps its place in the
            // block's sort table.
            if (owner != null && !DxfDatabase.SameHandle(left, owner))
            {
                Resorted(handle, left, owner);
            }

            if (space.Kind != DxfSpaceKind.Block)
            {
                GrowBy(to);
            }

            Edited();
            return to;
        }

        /// <summary>
        /// Moves an entity between the sort tables of the blocks it leaves and enters, as AutoCAD's does: out of each
        /// SORTENTSTABLE of the block it left (its 331 and the 5 after it taken out), and last into that of the block it enters
        /// where that block has one, its own handle as its sort handle; every other table as it is.
        /// </summary>
        private void Resorted(string entity, string left, string entered)
        {
            if (entity == null)
            {
                return;
            }

            foreach (Section section in _sections)
            {
                if (section.Name != "OBJECTS")
                {
                    continue;
                }

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;

                    if (record.Type != "SORTENTSTABLE")
                    {
                        return false;
                    }

                    List<Pair> pairs = PairsOf(record);
                    int data = DataAt(record, pairs);
                    int body = BodyAt(record, pairs, data);
                    string block = null;

                    for (int i = body + 1; body >= 0 && i < data && block == null; i++)
                    {
                        if (pairs[i].Code == 330)
                        {
                            block = Text(record, pairs[i]).Trim();
                        }
                    }

                    bool leaves = string.Equals(block, left, StringComparison.OrdinalIgnoreCase);
                    bool enters = string.Equals(block, entered, StringComparison.OrdinalIgnoreCase);

                    if (!leaves && !enters)
                    {
                        return false;
                    }

                    var b = new Builder(this);
                    bool changed = false;

                    for (int i = 0; i < pairs.Count; i++)
                    {
                        if (i == data && enters)
                        {
                            b.Group(331, entity);
                            b.Group(5, entity);
                            changed = true;
                        }

                        if (
                            leaves
                            && i > body
                            && i < data
                            && pairs[i].Code == 331
                            && string.Equals(Text(record, pairs[i]).Trim(), entity, StringComparison.OrdinalIgnoreCase)
                        )
                        {
                            changed = true;

                            int next = i + 1;

                            while (next < data && pairs[next].Code == 999)
                            {
                                next++;
                            }

                            if (next < data && pairs[next].Code == 5)
                            {
                                i = next;
                            }

                            continue;
                        }

                        b.Raw(record, pairs[i]);
                    }

                    if (data == pairs.Count && enters)
                    {
                        b.Group(331, entity);
                        b.Group(5, entity);
                        changed = true;
                    }

                    if (!changed)
                    {
                        return false;
                    }

                    now = b.Done(record.Type);
                    return true;
                });
            }
        }

        /// <summary>Whether the file's CLASSES section lists a class of a DXF name (its group 1), as an object of a class not built in needs.</summary>
        internal bool HasClass(string dxfName)
        {
            if (_classesListed != null)
            {
                return _classesListed.Contains(dxfName);
            }

            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Section section in _sections)
            {
                if (section.Name != "CLASSES")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    if (record.Type == "CLASS")
                    {
                        listed.Add((Record(record).Text(1) ?? string.Empty).Trim());
                    }
                }
            }

            _classesListed = listed;
            return listed.Contains(dxfName);
        }

        /// <summary>The handle of the named object dictionary, the first DICTIONARY of the OBJECTS section; null where there is none.</summary>
        /// <summary>
        /// The handle of the root dictionary as <see cref="RootDictionaryHandle"/> finds it, kept while its record stands, so
        /// that a lookup through it, as the fields of 6 000 texts taken out each look for the drawing's list of fields, reads
        /// no section: the root is the first DICTIONARY of the OBJECTS section, and the library puts new objects after it.
        /// </summary>
        internal string KeptRootDictionaryHandle()
        {
            if (
                _keptRoot == null
                || !(ObjectItem(_keptRoot) is DxfItem item)
                || item.IsRemoved
                || item.Type != "DICTIONARY"
            )
            {
                _keptRoot = RootDictionaryHandle();
            }

            return _keptRoot;
        }

        private string _keptRoot;

        internal string RootDictionaryHandle()
        {
            Rec? root = RootDictionary();
            return root != null && HandleOf(root.Value, out ulong handle)
                ? handle.ToString("X", CultureInfo.InvariantCulture)
                : null;
        }

        #endregion
    }
}
