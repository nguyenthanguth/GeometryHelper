using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // The conversion of a drawing of R12 to a later version, as AutoCAD 2021 brings one to its own on opening it: the empty
    // drawing of the version (DxfWriter) is given the header variables, table records, blocks and entities of the R12 one,
    // every entity with its handle, with the subclass markers, owners, block records and dictionaries the version has.
    internal sealed partial class DxfVersionConverter
    {
        /// <summary>
        /// The drawing of an R12 file in the version, as the bytes of a DXF; <paramref name="kept"/> the text instead where
        /// the bytes are not what is kept of it, as <see cref="ConvertToBytes"/>.
        /// </summary>
        /// <param name="source">The R12 drawing.</param>
        /// <param name="target">The version, as 1032.</param>
        /// <param name="skeleton">The text of the empty drawing of the version.</param>
        /// <param name="said">What was changed in a way worth telling, a sentence each.</param>
        /// <param name="stop">What stops the conversion.</param>
        /// <param name="length">How many bytes of the array are the file's.</param>
        /// <param name="kept">The text where the bytes are not given.</param>
        /// <exception cref="NotSupportedException">Thrown when the drawing holds a record R12 has not.</exception>
        /// <exception cref="OverflowException">Thrown when a handle of the drawing leaves no room for new ones.</exception>
        internal static byte[] FromR12(
            DxfFile source,
            int target,
            string skeleton,
            IList<string> said,
            CancellationToken stop,
            out int length,
            out string kept
        )
        {
            var read = new DxfVersionConverter(target, false);
            read.Read(source, null);
            stop.ThrowIfCancellationRequested();
            var made = new DxfVersionConverter(target, false);
            made.Read(skeleton);
            new R12Upgrade(read, made, stop).Run(said);
            stop.ThrowIfCancellationRequested();
            return made.WriteBytes(out length, out kept, out _);
        }

        /// <summary>The text of an empty drawing with no dimension variable but the current style's name.</summary>
        internal static string WithoutDimensions(string empty, int target)
        {
            var converter = new DxfVersionConverter(target, false);
            converter.Read(empty);
            converter
                .Find("HEADER")
                .Records.RemoveAll(r =>
                    r.Groups[0].Value.StartsWith("$DIM", StringComparison.Ordinal) && r.Groups[0].Value != "$DIMSTYLE"
                );
            byte[] bytes = converter.WriteBytes(out int length, out string kept, out _);
            return bytes != null ? Encoding.UTF8.GetString(bytes, 0, length) : kept;
        }

        private sealed partial class R12Upgrade
        {
            // The variables of R12 that no later version writes, and those the converted drawing is given anew.
            private static readonly HashSet<string> NotKept = new HashSet<string>(StringComparer.Ordinal)
            {
                "$ACADVER",
                "$HANDSEED",
                "$HANDLING",
                "$DRAGMODE",
                "$OSMODE",
                "$BLIPMODE",
                "$COORDS",
                "$ATTDIA",
                "$ATTREQ",
            };

            // What AutoCAD 2021 gives a drawing of R12 that says nothing of them.
            private static readonly (string Name, int[] Codes, string[] Values)[] Defaults =
            {
                ("$INSUNITS", new[] { 70 }, new[] { "0" }),
                ("$MEASUREMENT", new[] { 70 }, new[] { "0" }),
                ("$TEXTSIZE", new[] { 40 }, new[] { "0.2" }),
                ("$TEXTSTYLE", new[] { 7 }, new[] { "Standard" }),
                ("$CLAYER", new[] { 8 }, new[] { "0" }),
                ("$DIMSTYLE", new[] { 2 }, new[] { "Standard" }),
                ("$LIMMIN", new[] { 10, 20 }, new[] { "0.0", "0.0" }),
                ("$LIMMAX", new[] { 10, 20 }, new[] { "12.0", "9.0" }),
                ("$PLIMMIN", new[] { 10, 20 }, new[] { "0.0", "0.0" }),
                ("$PLIMMAX", new[] { 10, 20 }, new[] { "12.0", "9.0" }),
            };

            private static readonly string[] TableNames =
            {
                "VPORT",
                "LTYPE",
                "LAYER",
                "STYLE",
                "VIEW",
                "UCS",
                "APPID",
                "DIMSTYLE",
            };

            private static readonly Dictionary<string, string> TableMarkers = new Dictionary<string, string>(
                StringComparer.Ordinal
            )
            {
                ["VPORT"] = "AcDbViewportTableRecord",
                ["LTYPE"] = "AcDbLinetypeTableRecord",
                ["LAYER"] = "AcDbLayerTableRecord",
                ["STYLE"] = "AcDbTextStyleTableRecord",
                ["VIEW"] = "AcDbViewTableRecord",
                ["UCS"] = "AcDbUCSTableRecord",
                ["APPID"] = "AcDbRegAppTableRecord",
                ["DIMSTYLE"] = "AcDbDimStyleTableRecord",
            };

            private readonly DxfVersionConverter _from;
            private readonly DxfVersionConverter _to;
            private readonly CancellationToken _stop;

            // The handles the converted drawing holds, those of R12 kept, and the next one free.
            private readonly HashSet<ulong> _used = new HashSet<ulong>();
            private ulong _next;

            // The handles the records of R12 give themselves: an override naming another names nothing.
            private readonly HashSet<ulong> _given = new HashSet<ulong>();

            // How many dimensions draw each picture block, by its name.
            private readonly Dictionary<string, int> _dimensionsOfPicture = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase
            );

            // The names each table holds, by table.
            private readonly Dictionary<string, HashSet<string>> _names = new Dictionary<string, HashSet<string>>(
                StringComparer.Ordinal
            );

            // The records each table is to be given, and the block records' handles by the name of the block.
            private readonly Dictionary<string, List<Record>> _rows = new Dictionary<string, List<Record>>(
                StringComparer.Ordinal
            );

            // The names of a space an INSERT names, whose ordinary blocks are still to be made.
            private readonly HashSet<string> _insertedSpaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            private readonly Dictionary<string, string> _blocks = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );
            private readonly Dictionary<string, string> _layerHandles = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );
            private readonly SortedDictionary<string, int> _notes = new SortedDictionary<string, int>(
                StringComparer.Ordinal
            );
            private string _modelRecord;
            private string _paperRecord;
            private string _standardStyle;
            private string _plotStyle;
            private int _count;

            internal R12Upgrade(DxfVersionConverter from, DxfVersionConverter to, CancellationToken stop)
            {
                _from = from;
                _to = to;
                _stop = stop;
            }

            internal void Run(IList<string> said)
            {
                _to._lineEnd = _from._lineEnd;
                _to._length = _from._length * 2;
                Section header = _from.Find("HEADER");
                Section tables = _from.Find("TABLES");
                Section blocks = _from.Find("BLOCKS");
                Section entities = _from.Find("ENTITIES");

                foreach (Section section in _from._sections)
                {
                    foreach (Record record in section.Records)
                    {
                        record.Groups.RemoveAll(g => g.Code == 999);
                        CleanExtendedData(record);
                    }
                }

                if (_from.Find("OBJECTS")?.Records.Count > 0)
                {
                    Note("The OBJECTS section, which a drawing of R12 has not, was left out.");
                }

                NumberHandles(header);
                ShiftSkeleton();
                _modelRecord = TableRecord("BLOCK_RECORD", "*Model_Space");
                _paperRecord = TableRecord("BLOCK_RECORD", "*Paper_Space");
                _plotStyle = _to.Find("TABLES")
                    .Records.First(r => r.Type == "LAYER")
                    .Groups.First(g => g.Code == 390)
                    .Value;

                // AutoCAD keeps an ordinary block of a space's name, empty, for an INSERT that names a space.
                foreach (
                    Record record in (entities?.Records ?? new List<Record>()).Concat(
                        blocks?.Records ?? new List<Record>()
                    )
                )
                {
                    if (record.Type == "INSERT" && First(record, 2) is string named && IsSpaceBlockOfR12(named))
                    {
                        _insertedSpaces.Add(named);
                    }
                }

                List<(Record Head, List<Record> Content, Record End)> defined = PicturesFirst(Blocks(blocks));
                Names(tables, blocks, entities);
                Tables(tables, defined);

                Section madeBlocks = _to.Find("BLOCKS");
                Section madeEntities = _to.Find("ENTITIES");

                foreach (
                    Record record in (entities?.Records ?? new List<Record>()).Concat(
                        blocks?.Records ?? new List<Record>()
                    )
                )
                {
                    if (record.Type == "DIMENSION" && First(record, 2) is string picture)
                    {
                        _dimensionsOfPicture.TryGetValue(picture, out int drawn);
                        _dimensionsOfPicture[picture] = drawn + 1;
                    }
                }

                foreach ((Record head, List<Record> content, Record end) in defined)
                {
                    string name = DxfVersionConverter.Name(head) ?? string.Empty;
                    bool model = IsSpace(name, "MODEL_SPACE");
                    bool paper = IsSpace(name, "PAPER_SPACE");

                    if (model || paper)
                    {
                        // What the blocks of the spaces hold is of the spaces, in ENTITIES from R13 on.
                        Entities(content, model ? _modelRecord : _paperRecord, paper, madeEntities.Records);

                        if (_blocks.TryGetValue(name, out string inserted) && _insertedSpaces.Remove(name))
                        {
                            madeBlocks.Records.Add(BlockHead(head, inserted));
                            madeBlocks.Records.Add(BlockEnd(end, head, inserted));
                        }

                        continue;
                    }

                    string owner = _blocks[name];
                    madeBlocks.Records.Add(BlockHead(head, owner));
                    Entities(content, owner, false, madeBlocks.Records);
                    madeBlocks.Records.Add(BlockEnd(end, head, owner));
                }

                if (entities != null)
                {
                    Entities(entities.Records, null, false, madeEntities.Records);
                }

                Header(header);
                Layouts(header);

                foreach (KeyValuePair<string, int> note in _notes)
                {
                    said?.Add(
                        note.Value == 1
                            ? note.Key
                            : note.Value.ToString(CultureInfo.InvariantCulture) + " x " + note.Key
                    );
                }
            }

            #region Handles

            private static bool Hex(string value, out ulong handle) =>
                ulong.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out handle);

            private static string Text(ulong handle) => handle.ToString("X", CultureInfo.InvariantCulture);

            private static int DataStart(Record record)
            {
                for (int i = 1; i < record.Groups.Count; i++)
                {
                    if (record.Groups[i].Code == 1001)
                    {
                        return i;
                    }
                }

                return record.Groups.Count;
            }

            // A point of extended data is 1010 to 1013, its y ten above and its z twenty above. AutoCAD 2021 writes a world
            // position, displacement or direction of R12 as x, a y and a z that count for nothing, then its y and z; as it
            // reads, each later y or z of a point replaces the one before, whatever the last digit of its code, and one with
            // no point before it is nothing it takes. Each point is kept as the three groups AutoCAD then holds: a drawing
            // of a later version with more is discarded ("Premature end of object"). It writes NAN for some numbers too,
            // which a later version may not hold either: nought stands there.
            private static void CleanExtendedData(Record record)
            {
                int start = DataStart(record);

                if (start == record.Groups.Count)
                {
                    return;
                }

                List<Group> source = record.Groups;
                var kept = new List<Group>(source.Count);
                kept.AddRange(source.GetRange(0, start));

                for (int i = start; i < source.Count; i++)
                {
                    int code = source[i].Code;

                    if (IsOrdinate(code))
                    {
                        continue;
                    }

                    if (code < 1010 || code > 1013)
                    {
                        kept.Add(code >= 1040 && code <= 1042 ? Finite(source[i]) : source[i]);
                        continue;
                    }

                    Group x = source[i];
                    var y = new Group(code + 10, "0.0");
                    var z = new Group(code + 20, "0.0");

                    while (i + 1 < source.Count && IsOrdinate(source[i + 1].Code))
                    {
                        Group next = source[++i];

                        if (next.Code < 1030)
                        {
                            y = new Group(y.Code, next.Value);
                        }
                        else
                        {
                            z = new Group(z.Code, next.Value);
                        }
                    }

                    kept.Add(Finite(x));
                    kept.Add(Finite(y));
                    kept.Add(Finite(z));
                }

                record.Groups = kept;
            }

            // The y (1020 to 1023) or z (1030 to 1033) of a point of extended data.
            private static bool IsOrdinate(int code) => code >= 1020 && code <= 1033 && code % 10 <= 3;

            private static Group Finite(Group group) =>
                GeometryHelper.Export.Numbers.TryReadNotFinite(group.Value, out double _)
                    ? new Group(group.Code, "0.0")
                    : group;

            private static int HandleCode(Record record) => record.Type == "DIMSTYLE" ? 105 : 5;

            // The first free handle is above those of the drawing and above its $HANDSEED, so that a handle its extended data
            // names that no record has stays one no record has.
            private void NumberHandles(Section header, bool passBeyond = false)
            {
                ulong top = 0;

                foreach (Section section in _from._sections)
                {
                    if (section.Name == "HEADER")
                    {
                        continue;
                    }

                    foreach (Record record in section.Records)
                    {
                        int code = HandleCode(record);
                        int data = DataStart(record);

                        for (int i = 1; i < data; i++)
                        {
                            if (record.Groups[i].Code == code && Hex(record.Groups[i].Value, out ulong handle))
                            {
                                top = passBeyond && handle > Dwg.DwgFileWriter.LastHandle ? top : Math.Max(top, handle);
                                _given.Add(handle);
                            }
                        }
                    }
                }

                if (header != null)
                {
                    foreach (Record record in header.Records)
                    {
                        if (
                            record.Groups.Count > 1
                            && record.Groups[0].Value == "$HANDSEED"
                            && Hex(record.Groups[1].Value, out ulong seed)
                            && seed > 0
                            // A seed no drawing can have reached is passed over: AutoCAD gives no handle near it.
                            && seed <= Dwg.DwgFileWriter.LastHandle
                        )
                        {
                            top = Math.Max(top, seed - 1);
                        }
                    }
                }

                if (top > Dwg.DwgFileWriter.LastHandle)
                {
                    throw new OverflowException(
                        "The drawing of R12 holds the handle "
                            + Text(top)
                            + ", which leaves no room for the handles a later version needs."
                    );
                }

                _next = top;
            }

            // The handles of the empty drawing are moved above those of the R12 one.
            private void ShiftSkeleton()
            {
                ulong offset = _next;
                ulong top = offset;

                foreach (Section section in _to._sections)
                {
                    if (section.Name == "HEADER")
                    {
                        continue;
                    }

                    foreach (Record record in section.Records)
                    {
                        for (int i = 1; i < record.Groups.Count; i++)
                        {
                            Group group = record.Groups[i];
                            int code = group.Code;

                            if (
                                (
                                    code == 5
                                    || code == 105
                                    || (code >= 320 && code <= 369)
                                    || (code >= 390 && code <= 399)
                                )
                                && Hex(group.Value, out ulong handle)
                                && handle != 0
                            )
                            {
                                record.Groups[i] = new Group(code, Text(handle + offset));
                                top = Math.Max(top, handle + offset);
                            }
                        }
                    }
                }

                _next = top + 1;
            }

            private string New() => Text(_next++);

            // The handle of an R12 record: its own where it has one no other record took.
            private string Handle(Record record)
            {
                int code = HandleCode(record);
                int data = DataStart(record);

                for (int i = 1; i < data; i++)
                {
                    if (record.Groups[i].Code == code && Hex(record.Groups[i].Value, out ulong handle) && handle != 0)
                    {
                        if (_used.Add(handle))
                        {
                            return record.Groups[i].Value.Trim();
                        }

                        Note("A handle given twice was renumbered.");
                        break;
                    }
                }

                return New();
            }

            #endregion

            #region Names and tables

            private static string First(Record record, int code)
            {
                int data = DataStart(record);

                for (int i = 1; i < data; i++)
                {
                    if (record.Groups[i].Code == code)
                    {
                        return record.Groups[i].Value;
                    }
                }

                return null;
            }

            private static int Whole(Record record, int code) =>
                Number(First(record, code) ?? "0", out int value) ? value : 0;

            private static bool IsSpace(string name, string space) =>
                name.Length == space.Length + 1
                && (name[0] == '$' || name[0] == '*')
                && name.EndsWith(space, StringComparison.OrdinalIgnoreCase);

            // $MODEL_SPACE or $PAPER_SPACE, the names R12 gives the blocks of the spaces.
            private static bool IsSpaceBlockOfR12(string name) =>
                name.StartsWith("$", StringComparison.Ordinal)
                && (IsSpace(name, "MODEL_SPACE") || IsSpace(name, "PAPER_SPACE"));

            private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

            private string TableRecord(string table, string name)
            {
                Record found = _to.Find("TABLES")
                    .Records.First(r => r.Type == table && Same(DxfVersionConverter.Name(r), name));
                return HandleOf(found);
            }

            // The blocks of the drawing, each with its BLOCK, what it holds and its ENDBLK, and the handle of the block record
            // each but those of the spaces is given.
            private List<(Record Head, List<Record> Content, Record End)> Blocks(Section blocks)
            {
                var made = new List<(Record, List<Record>, Record)>();
                Record head = null;
                var content = new List<Record>();

                foreach (Record record in blocks?.Records ?? new List<Record>())
                {
                    if (record.Type == "BLOCK")
                    {
                        // A block that lacks its ENDBLK ends where the next begins: what it holds is kept.
                        if (head != null)
                        {
                            Block(made, head, content, Unended(head));
                        }

                        head = record;
                        content = new List<Record>();
                    }
                    else if (record.Type == "ENDBLK" && head != null)
                    {
                        Block(made, head, content, record);
                        head = null;
                    }
                    else if (head != null)
                    {
                        content.Add(record);
                    }
                }

                if (head != null)
                {
                    Block(made, head, content, Unended(head));
                }

                return made;
            }

            // The pictures of the dimensions a block holds go before the other blocks: AutoCAD 2021 writes them after it in
            // R12, and discards a drawing of a later version where a dimension names a block not yet defined ("Invalid Block
            // Name:*D33", of a symbol with dynamic constraints).
            private static List<(Record Head, List<Record> Content, Record End)> PicturesFirst(
                List<(Record Head, List<Record> Content, Record End)> defined
            )
            {
                var pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach ((Record head, List<Record> content, _) in defined)
                {
                    string name = DxfVersionConverter.Name(head) ?? string.Empty;

                    if (IsSpace(name, "MODEL_SPACE") || IsSpace(name, "PAPER_SPACE"))
                    {
                        continue;
                    }

                    foreach (Record record in content)
                    {
                        if (record.Type == "DIMENSION" && First(record, 2) is string picture)
                        {
                            pictures.Add(picture);
                        }
                    }
                }

                // OrderBy keeps the order of the file among each of the two kinds.
                return defined
                    .OrderBy(b => pictures.Contains(DxfVersionConverter.Name(b.Head) ?? string.Empty) ? 0 : 1)
                    .ToList();
            }

            private Record Unended(Record head)
            {
                Note("A block without its ENDBLK was closed where it ends.");
                var end = new Record();
                end.Groups.Add(new Group(0, "ENDBLK"));
                end.Groups.Add(new Group(8, First(head, 8) ?? "0"));
                return end;
            }

            // A block read whole, given its block record's handle. Of two of one name the first is kept, as a drawing of R12
            // is read; the blocks of the spaces are of the spaces, each of them.
            private void Block(List<(Record, List<Record>, Record)> made, Record head, List<Record> content, Record end)
            {
                string name = DxfVersionConverter.Name(head) ?? string.Empty;

                if (!IsSpace(name, "MODEL_SPACE") && !IsSpace(name, "PAPER_SPACE"))
                {
                    if (_blocks.ContainsKey(name))
                    {
                        Note("A second block of the name " + name + " was left out.");
                        return;
                    }

                    _blocks.Add(name, New());
                }
                else if (_insertedSpaces.Contains(name) && !_blocks.ContainsKey(name))
                {
                    _blocks.Add(name, New());
                }

                made.Add((head, content, end));
            }

            // The names the tables hold already, then those the drawing's records name that no table holds, which are added:
            // AutoCAD adds a layer it has not as it reads, and an application its extended data names.
            private void Names(Section tables, Section blocks, Section entities)
            {
                foreach (string table in TableNames)
                {
                    _names[table] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _rows[table] = new List<Record>();

                    foreach (Record record in _to.Find("TABLES").Records.Where(r => r.Type == table))
                    {
                        _names[table].Add(DxfVersionConverter.Name(record) ?? string.Empty);
                    }
                }

                string current = null;

                foreach (Record record in tables?.Records ?? new List<Record>())
                {
                    if (record.Type == "TABLE")
                    {
                        current = DxfVersionConverter.Name(record);
                    }
                    else if (record.Type == "ENDTAB")
                    {
                        current = null;
                    }
                    else if (current != null && _rows.ContainsKey(current) && record.Type == current)
                    {
                        _rows[current].Add(record);
                        _names[current].Add(DxfVersionConverter.Name(record) ?? string.Empty);
                    }
                }

                var layers = new List<string>();
                var linetypes = new List<string>();
                var applications = new List<string> { "ACAD" };
                var records = new List<Record>();
                records.AddRange(blocks?.Records ?? new List<Record>());
                records.AddRange(entities?.Records ?? new List<Record>());
                records.AddRange(TableNames.SelectMany(t => _rows[t]));
                records.AddRange(_rows["LAYER"]);

                foreach (Record record in records)
                {
                    int data = DataStart(record);
                    bool named = record.Type == "LAYER";

                    for (int i = 1; i < record.Groups.Count; i++)
                    {
                        Group group = record.Groups[i];

                        if (group.Code == 1001)
                        {
                            applications.Add(group.Value);
                        }
                        else if (group.Code == 1003)
                        {
                            // AutoCAD 2021 discards a drawing whose extended data names a layer it has not.
                            layers.Add(group.Value);
                        }
                        else if (i < data && group.Code == 8 && record.Type != "VPORT")
                        {
                            layers.Add(group.Value);
                        }
                        else if (i < data && group.Code == 6 && (named || record.Type != "DIMSTYLE"))
                        {
                            linetypes.Add(group.Value);
                        }
                    }
                }

                Missing("APPID", applications, name => new[] { new Group(70, "0") });
                Missing("LTYPE", linetypes.Where(n => !Same(n, "ByLayer") && !Same(n, "ByBlock")), name =>
                    new[]
                    {
                        new Group(70, "0"),
                        new Group(3, string.Empty),
                        new Group(72, "65"),
                        new Group(73, "0"),
                        new Group(40, "0.0"),
                    }
                );
                Missing("LAYER", layers, name =>
                    new[] { new Group(70, "0"), new Group(62, "7"), new Group(6, "Continuous") }
                );
            }

            private void Missing(string table, IEnumerable<string> names, Func<string, IEnumerable<Group>> body)
            {
                foreach (string name in names)
                {
                    if (name.Length > 0 && _names[table].Add(name))
                    {
                        var record = new Record();
                        record.Groups.Add(new Group(0, table));
                        record.Groups.Add(new Group(2, name));
                        record.Groups.AddRange(body(name));
                        _rows[table].Add(record);
                    }
                }
            }

            private void Tables(Section source, List<(Record Head, List<Record> Content, Record End)> blocks)
            {
                Section made = _to.Find("TABLES");
                var records = new List<Record>(made.Records.Count);
                string current = null;
                string owner = null;
                var held = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
                Record head = null;
                int count = 0;

                // The handles of the layers and of the text style Standard are asked for by what follows.
                foreach (Record record in made.Records)
                {
                    if (record.Type == "LAYER")
                    {
                        _layerHandles[DxfVersionConverter.Name(record)] = HandleOf(record);
                    }
                    else if (record.Type == "STYLE" && Same(DxfVersionConverter.Name(record), "Standard"))
                    {
                        _standardStyle = HandleOf(record);
                    }
                }

                foreach (Record record in made.Records)
                {
                    switch (record.Type)
                    {
                        case "TABLE":
                            current = DxfVersionConverter.Name(record);
                            owner = First(record, 5);
                            head = record;
                            count = 0;
                            held.Clear();
                            records.Add(record);
                            break;
                        case "ENDTAB":
                            if (current != null && _rows.TryGetValue(current, out List<Record> rows))
                            {
                                count += Rows(current, rows, owner, held, records);
                            }
                            else if (current == "BLOCK_RECORD")
                            {
                                Record model = records.First(r => r.Type == "BLOCK_RECORD");

                                var recorded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                                foreach ((Record block, _, _) in blocks)
                                {
                                    string name = DxfVersionConverter.Name(block) ?? string.Empty;

                                    if (_blocks.TryGetValue(name, out string handle) && recorded.Add(name))
                                    {
                                        records.Add(BlockRecord(model, name, handle, owner));
                                        count++;
                                    }
                                }
                            }

                            SetCount(head, count);

                            if (current == "DIMSTYLE")
                            {
                                Set(head, 71, count.ToString(CultureInfo.InvariantCulture));
                            }

                            records.Add(record);
                            current = null;
                            break;
                        default:
                            // The empty drawing's ISO-25 is none of this one's: AutoCAD converts with Standard.
                            if (
                                current == "DIMSTYLE"
                                && !Same(DxfVersionConverter.Name(record), "Standard")
                                && !Names(current, DxfVersionConverter.Name(record))
                            )
                            {
                                break;
                            }

                            count++;
                            records.Add(record);

                            if (current != null && !held.ContainsKey(DxfVersionConverter.Name(record) ?? string.Empty))
                            {
                                held.Add(DxfVersionConverter.Name(record) ?? string.Empty, record);
                            }

                            break;
                    }
                }

                made.Records.Clear();
                made.Records.AddRange(records);
            }

            private bool Names(string table, string name) =>
                _rows.TryGetValue(table, out List<Record> rows)
                && rows.Exists(row => Same(DxfVersionConverter.Name(row), name));

            private void SetCount(Record table, int count) =>
                Set(table, 70, count.ToString(CultureInfo.InvariantCulture));

            private static void Set(Record record, int code, string value)
            {
                for (int i = 1; i < record.Groups.Count; i++)
                {
                    if (record.Groups[i].Code == code)
                    {
                        record.Groups[i] = new Group(code, value);
                        return;
                    }
                }
            }

            private static Record BlockRecord(Record model, string name, string handle, string owner)
            {
                var made = new Record();

                foreach (Group group in model.Groups)
                {
                    int code = group.Code;
                    made.Groups.Add(
                        code == 5 ? new Group(5, handle)
                        : code == 330 ? new Group(330, owner)
                        : code == 2 ? new Group(2, name)
                        : code == 340 ? new Group(340, "0")
                        : group
                    );
                }

                return made;
            }

            // The records of R12 of a table: one of a name the empty drawing has gives it its values, the others are added.
            private int Rows(
                string table,
                List<Record> rows,
                string owner,
                Dictionary<string, Record> held,
                List<Record> records
            )
            {
                int added = 0;
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Record row in rows)
                {
                    string name = DxfVersionConverter.Name(row) ?? string.Empty;
                    Record standing = null;
                    // A style of a shape file has no name, and each one is a record.
                    bool shape = table == "STYLE" && (Whole(row, 70) & 1) != 0;
                    bool first = !shape && taken.Add(name);

                    // Viewports of one name are the tiles of one layout of the screen: each is a record.
                    if (!first && !shape && table != "VPORT")
                    {
                        continue;
                    }

                    if (first)
                    {
                        held.TryGetValue(name, out standing);
                    }

                    List<Group> body = Body(table, row, out List<Group> data);

                    if (standing != null)
                    {
                        Merge(standing, body, data);
                    }
                    else
                    {
                        string handle = Handle(row);
                        var record = new Record();
                        record.Groups.Add(new Group(0, table));
                        record.Groups.Add(new Group(table == "DIMSTYLE" ? 105 : 5, handle));
                        record.Groups.Add(new Group(330, owner));
                        record.Groups.Add(new Group(100, "AcDbSymbolTableRecord"));
                        record.Groups.Add(new Group(100, TableMarkers[table]));
                        record.Groups.Add(new Group(2, name));
                        record.Groups.AddRange(body);

                        if (table == "LAYER")
                        {
                            _layerHandles[name] = handle;

                            if (Same(name, "Defpoints"))
                            {
                                record.Groups.Add(new Group(290, "0"));
                            }

                            // A drawing of R13 or R14 has none (DxfVersionConverter.Complete.cs).
                            if (_plotStyle != null)
                            {
                                record.Groups.Add(new Group(390, _plotStyle));
                            }
                        }

                        record.Groups.AddRange(data);
                        records.Add(record);
                        added++;
                    }
                }

                return added;
            }

            // The groups of a record of R12 after its name, in the forms of R13 on, and its extended data.
            private List<Group> Body(string table, Record row, out List<Group> data)
            {
                var body = new List<Group>(row.Groups.Count);
                int start = DataStart(row);
                data = row.Groups.GetRange(start, row.Groups.Count - start);
                var arrows = new List<Group>();

                for (int i = 1; i < start; i++)
                {
                    Group group = row.Groups[i];
                    int code = group.Code;

                    if (code == 2 || code == 330 || code == (table == "DIMSTYLE" ? 105 : 5))
                    {
                        // In a DIMSTYLE of R12 the group 5 names the arrowhead, the handle being 105.
                        continue;
                    }

                    if (table == "DIMSTYLE" && code >= 3 && code <= 7)
                    {
                        if (group.Value.Length == 0)
                        {
                            continue;
                        }

                        if (code >= 5)
                        {
                            // The arrowheads are named by the handles of their block records from R2000 on.
                            if (_blocks.TryGetValue(group.Value, out string block))
                            {
                                arrows.Add(new Group(342 + code - 5, block));
                            }
                            else
                            {
                                Note("A dimension style names an arrowhead block the drawing has not: left out.");
                            }

                            continue;
                        }
                    }

                    body.Add(group);

                    // R13 on names what each dash of a linetype is made of.
                    if (table == "LTYPE" && code == 49)
                    {
                        body.Add(new Group(74, "0"));
                    }
                }

                if (table == "DIMSTYLE")
                {
                    body.AddRange(arrows);
                    body.Add(new Group(340, _standardStyle));
                }

                return body;
            }

            // A record of the empty drawing is given the values of the R12 record of its name: by code where it holds the code
            // once, else added.
            private static void Merge(Record standing, List<Group> body, List<Group> data)
            {
                int start = 0;

                for (int i = 1; i < standing.Groups.Count; i++)
                {
                    if (standing.Groups[i].Code == 2)
                    {
                        start = i + 1;
                        break;
                    }
                }

                var taken = new HashSet<int>();

                foreach (Group group in body)
                {
                    int at = -1;

                    for (int i = start; i < standing.Groups.Count; i++)
                    {
                        if (standing.Groups[i].Code == group.Code && !taken.Contains(i))
                        {
                            at = i;
                            break;
                        }
                    }

                    if (at < 0)
                    {
                        standing.Groups.Add(group);
                        at = standing.Groups.Count - 1;
                    }
                    else
                    {
                        standing.Groups[at] = group;
                    }

                    taken.Add(at);
                }

                standing.Groups.AddRange(data);
            }

            private Record BlockHead(Record source, string owner)
            {
                var made = new Record();
                made.Groups.Add(new Group(0, "BLOCK"));
                made.Groups.Add(new Group(5, Handle(source)));
                made.Groups.Add(new Group(330, owner));
                made.Groups.Add(new Group(100, "AcDbEntity"));
                made.Groups.Add(new Group(8, First(source, 8) ?? "0"));
                made.Groups.Add(new Group(100, "AcDbBlockBegin"));
                int start = DataStart(source);

                for (int i = 1; i < start; i++)
                {
                    int code = source.Groups[i].Code;

                    if (code != 5 && code != 8 && code != 67 && code != 330)
                    {
                        made.Groups.Add(source.Groups[i]);
                    }
                }

                made.Groups.AddRange(source.Groups.GetRange(start, source.Groups.Count - start));
                return made;
            }

            private Record BlockEnd(Record source, Record head, string owner)
            {
                var made = new Record();
                made.Groups.Add(new Group(0, "ENDBLK"));
                made.Groups.Add(new Group(5, Handle(source)));
                made.Groups.Add(new Group(330, owner));
                made.Groups.Add(new Group(100, "AcDbEntity"));
                made.Groups.Add(new Group(8, First(source, 8) ?? First(head, 8) ?? "0"));
                made.Groups.Add(new Group(100, "AcDbBlockEnd"));
                return made;
            }

            #endregion

            #region Entities

            private void Entities(List<Record> source, string owner, bool paper, List<Record> made)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    Record record = source[i];

                    if ((_count++ & 4095) == 0)
                    {
                        _stop.ThrowIfCancellationRequested();
                    }

                    // An entity of ENTITIES is of the space its group 67 says.
                    bool sheet = owner == null ? Whole(record, 67) == 1 : paper;
                    string space = owner ?? (sheet ? _paperRecord : _modelRecord);

                    if (record.Type == "POLYLINE")
                    {
                        int end = i + 1;

                        while (end < source.Count && source[end].Type == "VERTEX")
                        {
                            end++;
                        }

                        Record seqend = end < source.Count && source[end].Type == "SEQEND" ? source[end] : null;
                        Polyline(record, source, i + 1, end, seqend, space, sheet, made);
                        i = seqend == null ? end - 1 : end;
                    }
                    else if (record.Type == "INSERT")
                    {
                        Record insert = Mark(record, space, sheet);
                        made.Add(insert);

                        if (Whole(record, 66) == 1)
                        {
                            string handle = HandleOf(insert);

                            while (i + 1 < source.Count && source[i + 1].Type == "ATTRIB")
                            {
                                made.Add(Mark(source[++i], handle, sheet));
                            }

                            if (i + 1 < source.Count && source[i + 1].Type == "SEQEND")
                            {
                                made.Add(Mark(source[++i], handle, sheet));
                            }
                        }
                    }
                    else if (record.Type == "DIMENSION")
                    {
                        made.Add(Dimension(record, space, sheet));
                    }
                    else if (record.Type == "VIEWPORT")
                    {
                        made.Add(ViewportUp(record, space, sheet));
                    }
                    else
                    {
                        made.Add(Mark(record, space, sheet));
                    }
                }
            }

            // The head of an entity of R13 on: its type, handle, owner and the groups every entity has.
            private Record Head(Record source, string type, string owner, bool paper)
            {
                var made = new Record();
                made.Groups.Add(new Group(0, type));
                made.Groups.Add(new Group(5, Handle(source)));
                made.Groups.Add(new Group(330, owner));
                made.Groups.Add(new Group(100, "AcDbEntity"));

                if (paper)
                {
                    made.Groups.Add(new Group(67, "1"));
                }

                int data = DataStart(source);

                for (int i = 1; i < data; i++)
                {
                    int code = source.Groups[i].Code;

                    if (DxfFile.IsCommon(code) && code != 5 && code != 330 && code != 360 && code != 67 && code != 410)
                    {
                        made.Groups.Add(source.Groups[i]);
                    }
                }

                return made;
            }

            private void Data(Record source, Record made)
            {
                for (int i = DataStart(source); i < source.Groups.Count; i++)
                {
                    made.Groups.Add(source.Groups[i]);
                }
            }

            private Record Mark(Record source, string owner, bool paper)
            {
                string[] markers = DxfFile.R13Markers(
                    source.Type,
                    code => Whole(source, code),
                    out HashSet<int> late,
                    out bool allLate
                );

                if (markers == null)
                {
                    throw new NotSupportedException(
                        "The drawing of R12 holds a "
                            + source.Type
                            + ", which R12 has not: it cannot be brought to a later version."
                    );
                }

                Record made = Head(source, source.Type, owner, paper);
                int data = DataStart(source);

                for (int m = 0; m < markers.Length; m++)
                {
                    made.Groups.Add(new Group(100, markers[m]));
                    bool last = m == markers.Length - 1;

                    for (int i = 1; i < data; i++)
                    {
                        int code = source.Groups[i].Code;

                        if (DxfFile.IsCommon(code) || code == 100 || code == 102 || code == 105)
                        {
                            continue;
                        }

                        bool lateCode = allLate || (late != null && late.Contains(code));

                        if (markers.Length == 1 || lateCode == last)
                        {
                            made.Groups.Add(
                                code == 7 && source.Type != "SHAPE" ? Style(source.Groups[i]) : source.Groups[i]
                            );
                        }
                    }
                }

                // An attribute of R12 cannot be moved out of its block's place: AutoCAD locks its position (280), after
                // the version of its own record (280) R2010 brought.
                if ((source.Type == "ATTRIB" || source.Type == "ATTDEF") && _to._target >= 1021)
                {
                    if (_to._target >= 1024)
                    {
                        int at = made.Groups.FindIndex(g => g.Code == 100 && g.Value == markers[markers.Length - 1]);
                        made.Groups.Insert(at + 1, new Group(280, "0"));
                    }

                    made.Groups.Add(new Group(280, "1"));
                }

                Data(source, made);
                return made;
            }

            // A text of a style the drawing has not is drawn in Standard, as AutoCAD reads it.
            private Group Style(Group group)
            {
                if (group.Value.Length == 0 || _names["STYLE"].Contains(group.Value))
                {
                    return group;
                }

                Note("A text names a style the drawing has not: given Standard.");
                return new Group(group.Code, "Standard");
            }

            private void Note(string sentence) =>
                _notes[sentence] = _notes.TryGetValue(sentence, out int count) ? count + 1 : 1;

            // A polyline of two dimensions neither fitted nor holding data on a vertex is made lightweight with its handle, as
            // AutoCAD 2021 does on opening a drawing of R12 (PLINETYPE 2); any other keeps its vertices.
            private void Polyline(
                Record head,
                List<Record> source,
                int from,
                int to,
                Record seqend,
                string owner,
                bool paper,
                List<Record> made
            )
            {
                int flags = Whole(head, 70);
                bool light = (flags & (2 | 4 | 8 | 16 | 64)) == 0;

                for (int i = from; light && i < to; i++)
                {
                    light =
                        DataStart(source[i]) == source[i].Groups.Count && (Whole(source[i], 70) & (1 | 8 | 16)) == 0;
                }

                if (!light)
                {
                    Record polyline = Mark(head, owner, paper);
                    made.Add(polyline);
                    string handle = HandleOf(polyline);

                    // The vertices of a 3D polyline with no colour of their own take the polyline's, as AutoCAD 2021 gives
                    // them one as it reads R12; its AUDIT counts each that differs in a drawing of a later version.
                    string colour = (flags & 8) != 0 ? First(head, 62) : null;

                    for (int i = from; i < to; i++)
                    {
                        Record vertex = Mark(source[i], handle, paper);

                        if (colour != null && First(source[i], 62) == null)
                        {
                            int place = vertex.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbVertex");
                            vertex.Groups.Insert(place < 0 ? DataStart(vertex) : place, new Group(62, colour));
                        }

                        made.Add(vertex);
                    }

                    if (seqend != null)
                    {
                        made.Add(Mark(seqend, handle, paper));
                    }

                    return;
                }

                string startWidth = First(head, 40) ?? "0.0";
                string endWidth = First(head, 41) ?? "0.0";
                var vertices = new List<(string X, string Y, string Start, string End, string Bulge)>(to - from);

                for (int i = from; i < to; i++)
                {
                    Record vertex = source[i];
                    vertices.Add(
                        (
                            First(vertex, 10) ?? "0.0",
                            First(vertex, 20) ?? "0.0",
                            First(vertex, 40) ?? startWidth,
                            First(vertex, 41) ?? endWidth,
                            First(vertex, 42)
                        )
                    );
                }

                // AutoCAD makes a polyline of one vertex, or none, one of two.
                while (vertices.Count < 2)
                {
                    vertices.Add(
                        vertices.Count == 0 ? ("0.0", "0.0", startWidth, endWidth, (string)null) : vertices[0]
                    );
                }

                string width = vertices[0].Start;
                bool constant = vertices.All(v => SameValue(v.Start, width) && SameValue(v.End, width));
                Record light2d = Head(head, "LWPOLYLINE", owner, paper);
                List<Group> groups = light2d.Groups;
                groups.Add(new Group(100, "AcDbPolyline"));
                groups.Add(new Group(90, vertices.Count.ToString(CultureInfo.InvariantCulture)));
                groups.Add(new Group(70, (flags & (1 | 128)).ToString(CultureInfo.InvariantCulture)));

                if (constant)
                {
                    groups.Add(new Group(43, width));
                }

                string elevation = First(head, 30);

                if (elevation != null && !IsZero(elevation))
                {
                    groups.Add(new Group(38, elevation));
                }

                string thickness = First(head, 39);

                if (thickness != null && !IsZero(thickness))
                {
                    groups.Add(new Group(39, thickness));
                }

                foreach ((string x, string y, string start, string end, string bulge) in vertices)
                {
                    groups.Add(new Group(10, x));
                    groups.Add(new Group(20, y));

                    if (!constant)
                    {
                        groups.Add(new Group(40, start));
                        groups.Add(new Group(41, end));
                    }

                    if (bulge != null && !IsZero(bulge))
                    {
                        groups.Add(new Group(42, bulge));
                    }
                }

                foreach (int code in new[] { 210, 220, 230 })
                {
                    string value = First(head, code);

                    if (value != null)
                    {
                        groups.Add(new Group(code, value));
                    }
                }

                Data(head, light2d);
                made.Add(light2d);
            }

            private static bool SameValue(string a, string b) =>
                Numbers.TryRead(a, out double x)
                && Numbers.TryRead(b, out double y)
                && BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y);

            // The groups of a DIMENSION that all kinds have, under AcDbDimension; the others are of its kind.
            private static readonly HashSet<int> DimensionCommon = new HashSet<int>
            {
                2,
                10,
                20,
                30,
                11,
                21,
                31,
                12,
                22,
                32,
                70,
                1,
                71,
                72,
                41,
                42,
                51,
                53,
                210,
                220,
                230,
            };

            private Record Dimension(Record source, string owner, bool paper)
            {
                Record made = Head(source, "DIMENSION", owner, paper);
                List<Group> groups = made.Groups;
                int data = DataStart(source);
                int kind = Whole(source, 70) & 7;
                groups.Add(new Group(100, "AcDbDimension"));

                if (_to._target >= 1024)
                {
                    groups.Add(new Group(280, "0"));
                }

                for (int i = 1; i < data; i++)
                {
                    if (!DimensionCommon.Contains(source.Groups[i].Code))
                    {
                        continue;
                    }

                    // Bit 32 says the picture is this dimension's own, so that moving the dimension moves it: R12 has no such
                    // bit, and AutoCAD 2021 sets it where no other dimension draws the block.
                    if (
                        source.Groups[i].Code == 70
                        && First(source, 2) is string picture
                        && _dimensionsOfPicture.TryGetValue(picture, out int drawn)
                        && drawn == 1
                    )
                    {
                        groups.Add(new Group(70, (Whole(source, 70) | 32).ToString(CultureInfo.InvariantCulture)));
                    }
                    else
                    {
                        groups.Add(source.Groups[i]);
                    }
                }

                groups.Add(new Group(71, "5"));

                // A dimension of R12 that gives no measurement is read by AutoCAD as -1, and written so.
                if (First(source, 42) == null)
                {
                    groups.Add(new Group(42, "-1.0"));
                }
                string style = First(source, 3) ?? "Standard";

                if (!_names["DIMSTYLE"].Contains(style))
                {
                    Note("A dimension names a style the drawing has not: given Standard.");
                    style = "Standard";
                }

                groups.Add(new Group(3, style));
                string marker;
                int[] own;

                switch (kind)
                {
                    case 2:
                        marker = "AcDb2LineAngularDimension";
                        own = new[] { 13, 14, 15, 16 };
                        break;
                    case 3:
                        marker = "AcDbDiametricDimension";
                        own = new[] { 15, 40 };
                        break;
                    case 4:
                        marker = "AcDbRadialDimension";
                        own = new[] { 15, 40 };
                        break;
                    case 5:
                        marker = "AcDb3PointAngularDimension";
                        own = new[] { 13, 14, 15 };
                        break;
                    case 6:
                        marker = "AcDbOrdinateDimension";
                        own = new[] { 13, 14 };
                        break;
                    default:
                        marker = "AcDbAlignedDimension";
                        own = new[] { 13, 14, 50, 52 };
                        break;
                }

                groups.Add(new Group(100, marker));

                for (int i = 1; i < data; i++)
                {
                    int code = source.Groups[i].Code;

                    // The points of a dimension are three groups: x, y ten above it and z twenty above it.
                    int point = code >= 20 && code < 40 ? (code % 10) + 10 : code;

                    if (Array.IndexOf(own, point) >= 0)
                    {
                        groups.Add(source.Groups[i]);
                    }
                }

                // A rotated, horizontal or vertical dimension is a kind of the aligned one.
                if (kind == 0)
                {
                    groups.Add(new Group(100, "AcDbRotatedDimension"));
                }

                Overrides(source, made);
                return made;
            }

            // R12 names the arrowheads of an override by name (1070 5, 6 or 7, then 1000): from R2000 on by the handle of the
            // block record (1070 342, 343 or 344, then 1005).
            private void Overrides(Record source, Record made)
            {
                string application = null;

                for (int i = DataStart(source); i < source.Groups.Count; i++)
                {
                    Group group = source.Groups[i];

                    if (group.Code == 1001)
                    {
                        application = group.Value;
                    }

                    if (
                        application == "ACAD"
                        && group.Code == 1070
                        && i + 1 < source.Groups.Count
                        && source.Groups[i + 1].Code == 1000
                        && Number(group.Value, out int variable)
                        && variable >= 5
                        && variable <= 7
                    )
                    {
                        string name = source.Groups[i + 1].Value;
                        string block = "0";

                        if (name.Length > 0 && !_blocks.TryGetValue(name, out block))
                        {
                            made.Groups.Add(group);
                            continue;
                        }

                        made.Groups.Add(new Group(1070, (337 + variable).ToString(CultureInfo.InvariantCulture)));
                        made.Groups.Add(new Group(1005, block));
                        i++;
                        continue;
                    }

                    // R12 has no handle on a table record, so a text style or a block an override names by one (1070 340 to
                    // 344, then 1005) may be none of the drawing: AutoCAD keeps it, and its AUDIT reports it.
                    if (
                        application == "ACAD"
                        && group.Code == 1070
                        && i + 1 < source.Groups.Count
                        && source.Groups[i + 1].Code == 1005
                        && Number(group.Value, out int named)
                        && named >= 340
                        && named <= 344
                        && Hex(source.Groups[i + 1].Value, out ulong target)
                        && target != 0
                        && !_given.Contains(target)
                    )
                    {
                        Note("An override of a dimension naming a handle the drawing has not was left out.");
                        i++;
                        continue;
                    }

                    made.Groups.Add(group);
                }
            }

            // A viewport of R12 keeps its view in its extended data (ACAD MVIEW): from R2000 on it is in its groups as well.
            // A DWG keeps a viewport that is off (68 = 0) by the flag 0x20000 of its status, so the flag is set for one.
            private Record ViewportUp(Record source, string owner, bool paper)
            {
                Record made = Head(source, "VIEWPORT", owner, paper);
                List<Group> groups = made.Groups;
                groups.Add(new Group(100, "AcDbViewport"));

                foreach (int code in new[] { 10, 20, 30, 40, 41, 68, 69 })
                {
                    string value = First(source, code);

                    if (value != null)
                    {
                        groups.Add(new Group(code, value));
                    }
                }

                int off = Number(First(source, 68) ?? "1", out int on) && on == 0 ? 0x20000 : 0;
                var reals = new List<string>();
                var points = new List<string>();
                var wholes = new List<int>();
                var frozen = new List<string>();
                bool view = false;

                for (int i = DataStart(source); i < source.Groups.Count; i++)
                {
                    Group group = source.Groups[i];

                    if (group.Code == 1000 && group.Value == "MVIEW")
                    {
                        view = true;
                    }
                    else if (view && group.Code == 1001)
                    {
                        break;
                    }
                    else if (view && group.Code == 1040)
                    {
                        reals.Add(group.Value);
                    }
                    else if (view && (group.Code == 1010 || group.Code == 1020 || group.Code == 1030))
                    {
                        points.Add(group.Value);
                    }
                    else if (view && group.Code == 1070 && Number(group.Value, out int whole))
                    {
                        wholes.Add(whole);
                    }
                    else if (view && group.Code == 1003)
                    {
                        frozen.Add(group.Value);
                    }
                }

                // 1070: the version, then mode, circle zoom, fast zoom, icon, snap, grid, snap style, isopair, hidden plot.
                // 1040: twist, height, centre x and y, lens, front, back, snap angle, snap base, snap and grid spacing.
                if (points.Count >= 6 && reals.Count >= 14 && wholes.Count >= 9)
                {
                    void Add(int code, string value) => groups.Add(new Group(code, value));
                    Add(12, reals[2]);
                    Add(22, reals[3]);
                    Add(13, reals[8]);
                    Add(23, reals[9]);
                    Add(14, reals[10]);
                    Add(24, reals[11]);
                    Add(15, reals[12]);
                    Add(25, reals[13]);
                    Add(16, points[3]);
                    Add(26, points[4]);
                    Add(36, points[5]);
                    Add(17, points[0]);
                    Add(27, points[1]);
                    Add(37, points[2]);
                    Add(42, reals[4]);
                    Add(43, reals[5]);
                    Add(44, reals[6]);
                    Add(45, reals[1]);
                    // MVIEW holds the two angles in radians, the groups in degrees.
                    Add(50, Turned(reals[7], 180.0, Math.PI));
                    Add(51, Turned(reals[0], 180.0, Math.PI));
                    Add(72, wholes[2].ToString(CultureInfo.InvariantCulture));

                    foreach (string name in frozen)
                    {
                        if (_layerHandles.TryGetValue(name, out string layer))
                        {
                            Add(331, layer);
                        }
                    }

                    int icon = wholes[4];
                    int status =
                        0x8000
                        | (wholes[1] & 31)
                        | ((icon & 1) << 5)
                        | (((icon >> 1) & 1) << 6)
                        | ((wholes[5] & 1) << 8)
                        | ((wholes[6] & 1) << 9)
                        | ((wholes[7] & 1) << 10)
                        | (
                            wholes[8] == 1 ? 0x1000
                            : wholes[8] == 2 ? 0x2000
                            : 0
                        )
                        | (wholes.Count > 9 ? (wholes[9] & 1) << 11 : 0)
                        | off;
                    Add(90, status.ToString(CultureInfo.InvariantCulture));
                    Add(1, string.Empty);
                    Add(281, "0");
                    Add(71, "0");
                    Add(74, "0");

                    // The hidden lines left out of a plot: AutoCAD goes by the shade plot (170, from R2004), not by 0x800 alone.
                    if ((status & 0x800) != 0 && _to._target >= 1018)
                    {
                        Add(170, "2");
                    }
                }
                else
                {
                    // A viewport of another program, with no view in its extended data, looks straight down.
                    foreach (int code in new[] { 12, 22 })
                    {
                        groups.Add(new Group(code, First(source, code) ?? "0.0"));
                    }

                    groups.Add(new Group(16, "0.0"));
                    groups.Add(new Group(26, "0.0"));
                    groups.Add(new Group(36, "1.0"));
                    groups.Add(new Group(45, First(source, 45) ?? First(source, 41) ?? "1.0"));

                    if (off != 0)
                    {
                        groups.Add(new Group(90, off.ToString(CultureInfo.InvariantCulture)));
                    }
                }

                Data(source, made);

                // The view stands in the groups now. Left in the extended data, it is what AutoCAD 2021 writes back into R12,
                // whatever was changed in the groups since.
                if (view && points.Count >= 6 && reals.Count >= 14 && wholes.Count >= 9)
                {
                    RemoveView(groups);
                }

                return made;
            }

            // Takes the view out of the extended data of ACAD: its MVIEW and the braces after it, and the application's name
            // where no other data of it is left.
            private static void RemoveView(List<Group> groups)
            {
                int start = groups.FindIndex(g => g.Code == 1000 && g.Value == "MVIEW");

                if (start < 0)
                {
                    return;
                }

                int end = start + 1;

                for (int depth = 0; end < groups.Count && groups[end].Code != 1001; end++)
                {
                    if (groups[end].Code == 1002)
                    {
                        depth += groups[end].Value.Trim() == "{" ? 1 : -1;

                        if (depth == 0)
                        {
                            end++;
                            break;
                        }
                    }
                }

                groups.RemoveRange(start, end - start);

                if (groups[start - 1].Code == 1001 && (start == groups.Count || groups[start].Code == 1001))
                {
                    groups.RemoveAt(start - 1);
                }
            }

            #endregion

            #region Header and layouts

            private void Header(Section source)
            {
                Section made = _to.Find("HEADER");
                var at = new Dictionary<string, int>(StringComparer.Ordinal);

                for (int i = 0; i < made.Records.Count; i++)
                {
                    at[made.Records[i].Groups[0].Value] = i;
                }

                var given = new HashSet<string>(StringComparer.Ordinal);

                void Put(Record record)
                {
                    string name = record.Groups[0].Value;

                    if (at.TryGetValue(name, out int i))
                    {
                        made.Records[i] = record;
                    }
                    else
                    {
                        at[name] = made.Records.Count;
                        made.Records.Add(record);
                    }
                }

                foreach (Record record in source?.Records ?? new List<Record>())
                {
                    string name = record.Groups[0].Value;

                    if (!NotKept.Contains(name))
                    {
                        given.Add(name);
                        Put(record);
                    }
                }

                foreach ((string name, int[] codes, string[] values) in Defaults)
                {
                    if (!given.Contains(name))
                    {
                        var record = new Record();
                        record.Groups.Add(new Group(9, name));

                        for (int i = 0; i < codes.Length; i++)
                        {
                            record.Groups.Add(new Group(codes[i], values[i]));
                        }

                        Put(record);
                    }
                }

                // AutoCAD 2021 gives a drawing of R12 dimensions that are not associative to their objects (1).
                if (_to._target >= 1018 && !given.Contains("$DIMASSOC"))
                {
                    var assoc = new Record();
                    assoc.Groups.Add(new Group(9, "$DIMASSOC"));
                    assoc.Groups.Add(new Group(280, "1"));
                    Put(assoc);
                }

                var seed = new Record();
                seed.Groups.Add(new Group(9, "$HANDSEED"));
                seed.Groups.Add(new Group(5, Text(_next)));
                Put(seed);
            }

            // The limits and extents of the two layouts are those the header of R12 gives the spaces.
            private void Layouts(Section header)
            {
                Section made = _to.Find("HEADER");

                foreach (Record layout in _to.Find("OBJECTS").Records.Where(r => r.Type == "LAYOUT"))
                {
                    int marker = layout.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbLayout");

                    if (marker < 0)
                    {
                        continue;
                    }

                    bool model = layout.Groups.Skip(marker).Any(g => g.Code == 1 && Same(g.Value, "Model"));
                    string prefix = model ? "$" : "$P";

                    foreach (
                        (string variable, int code) in new[]
                        {
                            ("LIMMIN", 10),
                            ("LIMMAX", 11),
                            ("EXTMIN", 14),
                            ("EXTMAX", 15),
                        }
                    )
                    {
                        Record value = made.Records.Find(r => r.Groups[0].Value == prefix + variable);

                        if (value == null)
                        {
                            continue;
                        }

                        foreach (Group group in value.Groups.Skip(1))
                        {
                            // x, y and z of the point, ten apart.
                            int target = code + group.Code - 10;
                            int i = layout.Groups.FindIndex(marker, g => g.Code == target);

                            if (i >= 0)
                            {
                                layout.Groups[i] = new Group(target, group.Value);
                            }
                        }
                    }
                }
            }

            #endregion
        }
    }
}
