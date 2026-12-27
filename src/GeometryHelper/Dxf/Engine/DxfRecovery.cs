using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The tolerant reading of a damaged DXF, as <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/> reads one: the
    /// bytes taken as pairs of lines however they are broken, the sections, blocks and polylines closed, the numbers, handles and
    /// owners set right, and the file written again where anything was, so that <see cref="DxfFile"/> reads it as it reads a
    /// sound one. A sound file is given back as its own bytes. The ideas are ezdxf's <c>recover</c> module (MIT): pairs read
    /// on past a line that is not a group code, records outside every section gathered, and a number read from what it begins
    /// with; the code is the library's own.
    /// </summary>
    internal sealed class DxfRecovery
    {
        // AutoCAD's own entities, by the name of their group 0; any other is known only by the CLASSES section.
        private static readonly HashSet<string> Entities = new HashSet<string>(StringComparer.Ordinal)
        {
            "3DFACE",
            "3DSOLID",
            "ACAD_PROXY_ENTITY",
            "ACAD_TABLE",
            "ARC",
            "ARC_DIMENSION",
            "ATTDEF",
            "ATTRIB",
            "BODY",
            "CIRCLE",
            "DGNUNDERLAY",
            "DIMENSION",
            "DWFUNDERLAY",
            "ELLIPSE",
            "EXTRUDEDSURFACE",
            "HATCH",
            "HELIX",
            "IMAGE",
            "INSERT",
            "LARGE_RADIAL_DIMENSION",
            "LEADER",
            "LIGHT",
            "LINE",
            "LOFTEDSURFACE",
            "LWPOLYLINE",
            "MESH",
            "MLINE",
            "MPOLYGON",
            "MTEXT",
            "MULTILEADER",
            "NURBSURFACE",
            "OLE2FRAME",
            "OLEFRAME",
            "PDFUNDERLAY",
            "PLANESURFACE",
            "POINT",
            "POINTCLOUD",
            "POINTCLOUDEX",
            "POLYLINE",
            "RAY",
            "REGION",
            "REVOLVEDSURFACE",
            "SEQEND",
            "SHAPE",
            "SOLID",
            "SPLINE",
            "SUN",
            "SURFACE",
            "SWEPTSURFACE",
            "TEXT",
            "TOLERANCE",
            "TRACE",
            "VERTEX",
            "VIEWPORT",
            "WIPEOUT",
            "XLINE",
        };

        private static readonly string[] Order = { "HEADER", "CLASSES", "TABLES", "BLOCKS", "ENTITIES", "OBJECTS" };

        /// <summary>Whether a type is one of AutoCAD's own entities.</summary>
        internal static bool IsEntity(string type) => Entities.Contains(type);

        private readonly byte[] _bytes;
        private readonly int _length;
        private readonly int _start;
        private readonly bool _fix;
        private readonly bool _values;
        private readonly bool _inPlace;
        private readonly List<DxfRepair> _repairs;
        private readonly HashSet<ulong> _skippedHandles;
        private readonly List<Tag> _tags = new List<Tag>();
        private readonly Dictionary<int, byte[]> _own = new Dictionary<int, byte[]>();
        private readonly List<Section> _sections = new List<Section>();
        private readonly Dictionary<Record, ulong> _renamed = new Dictionary<Record, ulong>();
        private readonly Dictionary<Record, RecordEdit> _editsByRecord = new Dictionary<Record, RecordEdit>();
        private readonly ProgressSteps _steps;
        private int _step;
        private bool _changed;
        private bool _crlf;
        private bool _padded;
        private bool _markers;
        private bool _handles;
        private ulong _next;
        private ulong _most;
        private readonly HashSet<ulong> _usedHandles = new HashSet<ulong>();
        private ulong _fallbackHandle = 1;

        private DxfRecovery(
            byte[] bytes,
            int length,
            bool fix,
            bool values,
            bool inPlace,
            List<DxfRepair> repairs,
            HashSet<ulong> skippedHandles,
            ProgressSteps steps
        )
        {
            _steps = steps;
            _bytes = bytes;
            _length = length;
            _start = length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            _fix = fix;
            _values = values;
            _inPlace = inPlace;
            _repairs = repairs;
            _skippedHandles = skippedHandles;
        }

        /// <summary>An in-place handle and/or owner edit computed for one record of a section during <see cref="RunAudit"/>.</summary>
        internal sealed class RecordEdit
        {
            internal RecordEdit(string sectionName, int sectionOrdinal, int recordIndex)
            {
                SectionName = sectionName;
                SectionOrdinal = sectionOrdinal;
                RecordIndex = recordIndex;
            }

            /// <summary>
            /// The name of the section the record is in and which of the sections of that name it is (<see cref="SectionOrdinal"/>,
            /// 0 for the first): the section is found by them, not by its place, which a section made in the file since it was
            /// read would shift.
            /// </summary>
            internal string SectionName { get; }

            internal int SectionOrdinal { get; }

            internal int RecordIndex { get; }

            /// <summary>The places in the repairs of <see cref="RunAudit"/> of the findings this edit fixes: they are not fixed where it is not applied.</summary>
            internal List<int> Repairs { get; } = new List<int>();

            internal int HandleCode { get; set; }

            internal string NewHandle { get; set; }

            internal string NewOwner { get; set; }

            /// <summary>The handles of the record's extended data (1005) that name nothing, each to be written as nought.</summary>
            internal HashSet<string> LostData { get; set; }

            /// <summary>
            /// The handles the record points at with 360, the 350 of a DICTIONARY or a reactor, each to be written as another:
            /// those of a record copied with it, which was given a new handle too. Null for none.
            /// </summary>
            internal Dictionary<ulong, string> Pointers { get; set; }
        }

        /// <summary>The handles of the records as the file stands after the repairs, to tell whether a pointer names a record.</summary>
        internal HashSet<ulong> Handles { get; } = new HashSet<ulong>();

        /// <summary>The in-place record handle/owner edits collected by <see cref="RunAudit"/> when <c>fix</c> is true.</summary>
        internal List<RecordEdit> RecordEdits { get; } = new List<RecordEdit>();

        /// <summary>The <c>$HANDSEED</c> target computed by <see cref="RunAudit"/> when <c>fix</c> is true; 0 where unchanged.</summary>
        internal ulong NewHandseed { get; private set; }

        /// <summary>The greatest handle in the file after repairs.</summary>
        internal ulong MaxHandle { get; private set; }

        /// <summary>The bytes to be read: the file's own where nothing was repaired.</summary>
        internal byte[] Bytes { get; private set; }

        /// <summary>How many of <see cref="Bytes"/> are the file.</summary>
        internal int Length { get; private set; }

        /// <summary>
        /// Reads a file tolerantly and adds what it found to the repairs, each fixed or only found; the bytes written again where
        /// anything was fixed. The numbers are looked at only where asked, as <see cref="DxfDatabase.Audit(bool)"/> looks at those of
        /// the entities itself.
        /// </summary>
        internal static DxfRecovery Run(
            byte[] bytes,
            int length,
            bool fix,
            bool values,
            List<DxfRepair> repairs,
            ProgressSteps steps = null
        ) => RunCore(bytes, length, fix, values, false, repairs, null, steps);

        /// <summary>
        /// Checks an already-open drawing's handles, owners and <c>$HANDSEED</c> for <see cref="DxfDatabase.Audit(bool)"/>; when
        /// <paramref name="fix"/> is true, records the in-place edits (<see cref="RecordEdits"/> and <see cref="NewHandseed"/>)
        /// for <see cref="DxfFile.ApplyAuditRepairs"/> to apply directly to the open file. Handles in
        /// <paramref name="skippedHandles"/> (unread DWG object types left out by <see cref="Dwg.DwgReader"/>) are treated as
        /// live when checking record owners.
        /// </summary>
        internal static DxfRecovery RunAudit(
            byte[] bytes,
            int length,
            bool fix,
            List<DxfRepair> repairs,
            HashSet<ulong> skippedHandles = null,
            ProgressSteps steps = null
        ) => RunCore(bytes, length, fix, false, true, repairs, skippedHandles, steps);

        private static DxfRecovery RunCore(
            byte[] bytes,
            int length,
            bool fix,
            bool values,
            bool inPlace,
            List<DxfRepair> repairs,
            HashSet<ulong> skippedHandles,
            ProgressSteps steps
        )
        {
            var recovery = new DxfRecovery(bytes, length, fix, values, inPlace, repairs, skippedHandles, steps);
            steps?.Stage(0.0, 0.35);
            recovery.ReadPairs();
            steps?.Check();
            recovery.ReadEncoding();
            steps?.Stage(0.35, 0.5);
            recovery.ReadSections();

            if (values)
            {
                steps?.Stage(0.5, 0.6);
                recovery.CheckValues();
            }

            steps?.Stage(0.6, 0.65);
            recovery.CheckParts();
            recovery.IndexSectionRecords();
            steps?.Stage(0.65, 0.8);
            recovery.CheckHandles();
            recovery.CloseBlocks();
            steps?.Stage(0.8, 0.9);
            recovery.CheckOwners();
            steps?.Stage(0.9, 0.95);
            recovery.CheckReferences();
            recovery.CheckSeed();
            steps?.Check();

            if (fix && !inPlace && recovery._changed)
            {
                steps?.Stage(0.95, 1.0);
                recovery.Write();
            }
            else
            {
                recovery.Bytes = bytes;
                recovery.Length = length;
            }

            return recovery;
        }

        /// <summary>
        /// Makes the findings of the edits that were not applied (<see cref="DxfFile.ApplyAuditRepairs"/> gives them) findings
        /// only, in the repairs <see cref="RunAudit"/> was given: not fixed, and with no new handle said to be given.
        /// </summary>
        internal void NotFixed(IEnumerable<RecordEdit> skipped)
        {
            foreach (RecordEdit edit in skipped)
            {
                foreach (int at in edit.Repairs)
                {
                    _repairs[at] = _repairs[at].NotFixed();
                }
            }
        }

        private void IndexSectionRecords()
        {
            for (int s = 0; s < _sections.Count; s++)
            {
                List<Record> list = _sections[s].Records;

                for (int r = 0; r < list.Count; r++)
                {
                    list[r].SectionIndex = s;
                    list[r].RecordIndex = r;
                }
            }
        }

        private RecordEdit EditFor(Record record)
        {
            if (!_editsByRecord.TryGetValue(record, out RecordEdit edit))
            {
                Section section = _sections[record.SectionIndex];
                int ordinal = 0;

                for (int s = 0; s < record.SectionIndex; s++)
                {
                    ordinal += _sections[s].Name == section.Name ? 1 : 0;
                }

                edit = new RecordEdit(section.Name, ordinal, record.RecordIndex);
                _editsByRecord.Add(record, edit);
                RecordEdits.Add(edit);
            }

            return edit;
        }

        #region What a record is made of

        private readonly struct Tag
        {
            internal Tag(int code, int start, int end, int line)
            {
                Code = code;
                Start = start;
                End = end;
                Line = line;
            }

            internal int Code { get; }

            internal int Start { get; }

            internal int End { get; }

            internal int Line { get; }
        }

        private sealed class Record
        {
            internal Record(string type, int line)
            {
                Type = type;
                Line = line;
            }

            internal string Type { get; }

            internal int Line { get; }

            internal List<int> Tags { get; } = new List<int>();

            internal ulong Handle { get; set; }

            internal bool Made { get; set; }

            internal int SectionIndex { get; set; } = -1;

            internal int RecordIndex { get; set; } = -1;
        }

        private sealed class Section
        {
            internal Section(string name, Record head)
            {
                Name = name;
                Head = head;
            }

            internal string Name { get; }

            internal Record Head { get; }

            internal List<Record> Records { get; } = new List<Record>();
        }

        private string Text(int tag)
        {
            if (_own.TryGetValue(tag, out byte[] own))
            {
                return Ascii(own, 0, own.Length);
            }

            Tag t = _tags[tag];
            return Ascii(_bytes, t.Start, t.End);
        }

        private static string Ascii(byte[] bytes, int start, int end)
        {
            var chars = new char[end - start];

            for (int i = start; i < end; i++)
            {
                chars[i - start] = (char)bytes[i];
            }

            return new string(chars);
        }

        private int NewTag(int code, string value, int line)
        {
            _tags.Add(new Tag(code, -1, -1, line));
            _own[_tags.Count - 1] = Encoding.ASCII.GetBytes(value);
            return _tags.Count - 1;
        }

        private void SetValue(int tag, string value)
        {
            _own[tag] = Encoding.ASCII.GetBytes(value);
            _changed = true;
        }

        /// <summary>The first group of a code in a record, after its group 0, before its first subclass marker where asked; -1 where there is none.</summary>
        private int Find(Record record, int code, bool beforeMarker = false)
        {
            for (int i = 1; i < record.Tags.Count; i++)
            {
                int tag = record.Tags[i];
                int found = _tags[tag].Code;

                if (found == code)
                {
                    return tag;
                }

                if (beforeMarker && found == 100)
                {
                    break;
                }
            }

            return -1;
        }

        private string Value(Record record, int code)
        {
            int tag = Find(record, code);
            return tag < 0 ? null : Text(tag).Trim();
        }

        private void Report(
            DxfRepairKind kind,
            string problem,
            string fix,
            int line,
            string handle = null,
            bool fixable = true,
            DxfRepairAction actionWhenFixed = DxfRepairAction.Fixed,
            string objectType = null,
            string targetHandle = null
        )
        {
            bool done = _fix && fixable;
            DxfRepairAction action = done ? actionWhenFixed : DxfRepairAction.Reported;
            _repairs.Add(
                new DxfRepair(
                    kind,
                    problem + (done && fix != null ? "; " + fix : string.Empty) + ".",
                    line,
                    handle,
                    done,
                    action,
                    fixable,
                    objectType,
                    null,
                    targetHandle,
                    problem + "."
                )
            );
        }

        private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Hex(ulong value) => value.ToString("X", CultureInfo.InvariantCulture);

        private static string Said(string text) =>
            "'" + (text.Length > 24 ? text.Substring(0, 24) + "..." : text) + "'";

        #endregion

        #region Lines, pairs and sections

        /// <summary>
        /// Reads the lines as pairs of a group code and its value. A line where a code should stand that is not one is left out
        /// and the next read as the code, as ezdxf's <c>synced_bytes_loader</c> reads on; a run of such lines is said once.
        /// </summary>
        private void ReadPairs()
        {
            bool feeds = Array.IndexOf(_bytes, (byte)'\n', _start, _length - _start) >= 0;
            byte end = feeds ? (byte)'\n' : (byte)'\r';
            int at = _start;
            int line = 0;
            int badFirst = 0;
            int badLast = 0;
            string badText = null;

            if (!feeds && Array.IndexOf(_bytes, (byte)'\r', _start, _length - _start) >= 0)
            {
                Report(
                    DxfRepairKind.LineEnds,
                    "The lines of the file end with a carriage return alone",
                    "they were read as lines and written with line feeds",
                    0
                );
                _changed = true;
            }

            bool NextLine(out int start, out int stop)
            {
                start = at;
                stop = at;

                if (at >= _length)
                {
                    return false;
                }

                int found = Array.IndexOf(_bytes, end, at, _length - at);
                stop = found < 0 ? _length : found;
                at = found < 0 ? _length : found + 1;
                line++;

                if (feeds && stop > start && _bytes[stop - 1] == '\r')
                {
                    stop--;
                    _crlf = true;
                }

                return true;
            }

            void SayBad()
            {
                if (badFirst > 0)
                {
                    Report(
                        DxfRepairKind.BadGroupCode,
                        badFirst == badLast
                            ? "Line " + Number(badFirst) + " is not a group code (" + badText + ")"
                            : "Lines "
                                + Number(badFirst)
                                + " to "
                                + Number(badLast)
                                + " are not group codes, the first "
                                + badText,
                        badFirst == badLast ? "it was left out" : "they were left out",
                        badFirst
                    );
                    badFirst = 0;
                    _changed = true;
                }
            }

            while (NextLine(out int codeStart, out int codeEnd))
            {
                int codeLine = line;
                _steps?.At(_step++, at, _length);

                if (!TryCode(codeStart, codeEnd, out int code))
                {
                    if (badFirst == 0)
                    {
                        badFirst = codeLine;
                        badText = Said(Ascii(_bytes, codeStart, codeEnd));
                    }

                    badLast = codeLine;
                    continue;
                }

                SayBad();

                if (_tags.Count == 0)
                {
                    _padded = codeStart < codeEnd && _bytes[codeStart] == ' ';
                }

                if (!NextLine(out int valueStart, out int valueEnd))
                {
                    Report(
                        DxfRepairKind.MissingValue,
                        "The group code "
                            + Number(code)
                            + " on line "
                            + Number(codeLine)
                            + ", the last line, has no value",
                        "it was left out",
                        codeLine
                    );
                    _changed = true;
                    break;
                }

                _tags.Add(new Tag(code, valueStart, valueEnd, codeLine));
            }

            SayBad();
        }

        /// <summary>A group code: a whole number from 0 to 1071, spaces or tabs about it, as AutoCAD writes them.</summary>
        private bool TryCode(int start, int end, out int code)
        {
            code = 0;

            while (start < end && (_bytes[start] == ' ' || _bytes[start] == '\t'))
            {
                start++;
            }

            while (end > start && (_bytes[end - 1] == ' ' || _bytes[end - 1] == '\t'))
            {
                end--;
            }

            if (start == end || end - start > 4)
            {
                return false;
            }

            for (int i = start; i < end; i++)
            {
                if (_bytes[i] < '0' || _bytes[i] > '9')
                {
                    return false;
                }

                code = code * 10 + (_bytes[i] - '0');
            }

            return code <= 1071;
        }

        /// <summary>
        /// A file of R2007 or later, or one marked as UTF-8, whose bytes are not UTF-8: its text read in the code page its header
        /// names, Latin-1 where the runtime has not the page, and written as UTF-8, as it should have been.
        /// </summary>
        private void ReadEncoding()
        {
            string version = null;
            string page = null;

            for (int i = 0; i + 1 < _tags.Count && (version == null || page == null); i++)
            {
                if (_tags[i].Code == 9 && _tags[i + 1].Code == 1 && Text(i).Trim() == "$ACADVER")
                {
                    version = Text(i + 1).Trim();
                }
                else if (_tags[i].Code == 9 && _tags[i + 1].Code == 3 && Text(i).Trim() == "$DWGCODEPAGE")
                {
                    page = Text(i + 1).Trim();
                }
            }

            if (_start == 0 && string.CompareOrdinal(version ?? string.Empty, "AC1021") < 0)
            {
                return;
            }

            try
            {
                new UTF8Encoding(false, true).GetCharCount(_bytes, _start, _length - _start);
                return;
            }
            catch (DecoderFallbackException) { }

            bool windows1252 = false;
            Encoding read = Encoding.GetEncoding(28591);
            string named =
                page != null && page.StartsWith("ANSI_", StringComparison.OrdinalIgnoreCase)
                    ? page.Substring(5)
                    : "1252";

            try
            {
                if (int.TryParse(named, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                {
                    if (number == 1252)
                    {
                        windows1252 = true;
                    }
                    else if (number != 65001)
                    {
                        read = Encoding.GetEncoding(number);
                    }
                }
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { }

            int count = 0;

            for (int i = 0; i < _tags.Count; i++)
            {
                _steps?.At(i, _tags.Count);
                Tag tag = _tags[i];

                for (int b = tag.Start; b < tag.End; b++)
                {
                    if (_bytes[b] >= 0x80)
                    {
                        string decoded = read.GetString(_bytes, tag.Start, tag.End - tag.Start);
                        _own[i] = Encoding.UTF8.GetBytes(windows1252 ? DxfReader.Windows1252(decoded) : decoded);
                        count++;
                        break;
                    }
                }
            }

            Report(
                DxfRepairKind.Encoding,
                "The file is of "
                    + (version ?? "a version")
                    + ", whose text is UTF-8, but "
                    + Number(count)
                    + " of its values are not UTF-8",
                "they were read in the code page "
                    + (read.CodePage == 28591 ? "ISO-8859-1" : "ANSI_" + Number(read.CodePage))
                    + " and written as UTF-8",
                0
            );
            _changed = true;
        }

        /// <summary>
        /// Gathers the pairs into records and the records into sections, as ezdxf's <c>rebuild_sections</c> does: a section not
        /// closed is closed where the next opens or the file ends, an ENDSEC that closes nothing is left out, entities outside
        /// every section are moved into ENTITIES and other records there left out; then the sections put in AutoCAD's order, and
        /// ENTITIES added where there is none.
        /// </summary>
        private void ReadSections()
        {
            var records = new List<Record>();
            int before = 0;

            for (int i = 0; i < _tags.Count; i++)
            {
                _steps?.At(i, _tags.Count);

                if (_tags[i].Code == 0)
                {
                    records.Add(new Record(Text(i).Trim(), _tags[i].Line));
                }
                else if (records.Count == 0)
                {
                    before += _tags[i].Code == 999 ? 0 : 1;
                    continue;
                }

                if (records.Count > 0)
                {
                    records[records.Count - 1].Tags.Add(i);
                }
            }

            if (before > 0)
            {
                Report(
                    DxfRepairKind.SectionStructure,
                    Number(before) + " groups stand before the first record of the file",
                    "they were left out",
                    1
                );
                _changed = true;
            }

            if (records.Count == 0)
            {
                Report(
                    DxfRepairKind.Unreadable,
                    "Nothing of a DXF was found in the file, not one record: the drawing is empty",
                    null,
                    0,
                    null,
                    false
                );
            }

            Section open = null;
            var orphans = new List<Record>();
            bool ended = false;

            for (int r = 0; r < records.Count && !ended; r++)
            {
                Record record = records[r];
                _steps?.At(r, records.Count);

                switch (record.Type)
                {
                    case "SECTION":
                        if (open != null)
                        {
                            Report(
                                DxfRepairKind.SectionStructure,
                                "The section "
                                    + open.Name
                                    + " opened on line "
                                    + Number(open.Head.Line)
                                    + " has no ENDSEC before the SECTION on line "
                                    + Number(record.Line),
                                "it was closed there",
                                record.Line
                            );
                            _changed = true;
                        }

                        open = new Section(SectionName(record, r + 1 < records.Count ? records[r + 1] : null), record);
                        _sections.Add(open);
                        break;
                    case "ENDSEC":
                        if (open == null)
                        {
                            Report(
                                DxfRepairKind.SectionStructure,
                                "The ENDSEC on line " + Number(record.Line) + " closes no section",
                                "it was left out",
                                record.Line
                            );
                            _changed = true;
                        }

                        open = null;
                        break;
                    case "EOF":
                        ended = true;
                        break;
                    default:
                        // The lines of a SECTION and its name lost, a table, a block or a dictionary opens the section it is of.
                        string lost = open == null && !_inPlace ? LostSection(record.Type) : null;

                        if (open != null)
                        {
                            open.Records.Add(record);
                        }
                        else if (lost != null && !_sections.Exists(s => s.Name == lost))
                        {
                            Report(
                                DxfRepairKind.SectionStructure,
                                "The " + record.Type + " on line " + Number(record.Line) + " stands in no section",
                                "the section " + lost + " was opened there",
                                record.Line
                            );
                            _changed = true;
                            open = MadeSection(lost);
                            open.Records.Add(record);
                        }
                        else
                        {
                            bool entity = Entities.Contains(record.Type);
                            Report(
                                DxfRepairKind.SectionStructure,
                                "The " + record.Type + " on line " + Number(record.Line) + " stands in no section",
                                entity ? "it was moved into ENTITIES" : "it was left out",
                                record.Line
                            );
                            _changed = true;

                            if (entity)
                            {
                                orphans.Add(record);
                            }
                        }

                        break;
                }
            }

            if (!ended)
            {
                int last = _tags.Count > 0 ? _tags[_tags.Count - 1].Line + 1 : 0;
                Report(
                    DxfRepairKind.Truncated,
                    "The file ends on line "
                        + Number(last)
                        + " without the EOF that closes a DXF"
                        + (
                            open != null
                                ? ", inside the section " + open.Name + " opened on line " + Number(open.Head.Line)
                                : string.Empty
                        ),
                    open != null ? "the section was closed and the EOF written" : "the EOF was written",
                    last
                );
                _changed = true;
            }
            else if (open != null)
            {
                Report(
                    DxfRepairKind.SectionStructure,
                    "The section "
                        + open.Name
                        + " opened on line "
                        + Number(open.Head.Line)
                        + " has no ENDSEC before the EOF",
                    "it was closed there",
                    open.Head.Line
                );
                _changed = true;
            }

            _sections.RemoveAll(s => s.Name == null);
            _markers = records.Exists(r => Find(r, 100) >= 0);
            OrderSections(orphans);
        }

        // The section a record that only it holds opens: null for any other.
        private static string LostSection(string type) =>
            type == "TABLE" ? "TABLES"
            : type == "BLOCK" ? "BLOCKS"
            : type == "CLASS" ? "CLASSES"
            : type == "DICTIONARY" ? "OBJECTS"
            : null;

        /// <summary>The name of a section from its group 2; where it has none, the name of what its first record is, as ezdxf guesses it; null where nothing tells.</summary>
        private string SectionName(Record head, Record first)
        {
            int named = -1;

            for (int i = 1; i < head.Tags.Count; i++)
            {
                int code = _tags[head.Tags[i]].Code;

                if (code == 999)
                {
                    continue;
                }

                if (code == 2)
                {
                    named = head.Tags[i];
                }

                break;
            }

            if (named >= 0)
            {
                return Text(named).Trim();
            }

            string type = first?.Type;
            string name =
                Find(head, 9) >= 0 ? "HEADER"
                : type == "TABLE" ? "TABLES"
                : type == "BLOCK" ? "BLOCKS"
                : type == "CLASS" ? "CLASSES"
                : type == "DICTIONARY" ? "OBJECTS"
                : type != null && Entities.Contains(type) ? "ENTITIES"
                : null;
            Report(
                DxfRepairKind.SectionStructure,
                "The SECTION on line " + Number(head.Line) + " has no name",
                name != null ? "it was named " + name + " from what it holds" : "it was left out with what it holds",
                head.Line
            );
            _changed = true;

            if (name != null)
            {
                head.Tags.Insert(1, NewTag(2, name, head.Line));
            }

            return name;
        }

        private void OrderSections(List<Record> orphans)
        {
            Section entities = _sections.Find(s => s.Name == "ENTITIES");

            if (entities == null)
            {
                Report(
                    DxfRepairKind.MissingSection,
                    "The file has no ENTITIES section",
                    "an empty one was added",
                    0,
                    null,
                    !_inPlace
                );

                if (!_inPlace)
                {
                    entities = MadeSection("ENTITIES");
                    _changed = true;
                }
            }

            entities?.Records.AddRange(orphans);

            if (_markers && !_sections.Exists(s => s.Name == "HEADER"))
            {
                Report(
                    DxfRepairKind.MissingSection,
                    "The file has no HEADER, though its records are of R13 or later",
                    "one naming R2000 (AC1015) was added",
                    0,
                    null,
                    !_inPlace
                );

                if (!_inPlace)
                {
                    Section header = MadeSection("HEADER");
                    header.Head.Tags.Add(NewTag(9, "$ACADVER", 0));
                    header.Head.Tags.Add(NewTag(1, "AC1015", 0));
                    _changed = true;
                }
            }

            if (_markers)
            {
                foreach (string name in new[] { "TABLES", "BLOCKS", "OBJECTS" })
                {
                    if (!_sections.Exists(s => s.Name == name))
                    {
                        Report(
                            DxfRepairKind.MissingSection,
                            "The file has no "
                                + name
                                + " section, though its records are of R13 or later: what it held is lost, and a save puts the section "
                                + "in with what AutoCAD needs of it",
                            null,
                            0,
                            null,
                            false
                        );
                    }
                }
            }

            // Sections AutoCAD does not name in its order (THUMBNAILIMAGE, ACDSDATA) may stand anywhere; once the others are put
            // in order, they follow them.
            int Rank(Section s) => Array.IndexOf(Order, s.Name) < 0 ? Order.Length : Array.IndexOf(Order, s.Name);
            bool ordered = true;
            int before = -1;

            foreach (Section section in _sections)
            {
                if (Rank(section) < Order.Length)
                {
                    ordered &= Rank(section) >= before;
                    before = Rank(section);
                }
            }

            if (!ordered)
            {
                Report(
                    DxfRepairKind.SectionOrder,
                    "The sections are not in AutoCAD's order",
                    "they were put as HEADER, CLASSES, TABLES, BLOCKS, ENTITIES, OBJECTS",
                    0,
                    null,
                    !_inPlace
                );

                if (!_inPlace)
                {
                    var sorted = new List<KeyValuePair<int, Section>>();

                    for (int i = 0; i < _sections.Count; i++)
                    {
                        sorted.Add(new KeyValuePair<int, Section>(i, _sections[i]));
                    }

                    sorted.Sort(
                        (a, b) =>
                            Rank(a.Value) != Rank(b.Value)
                                ? Rank(a.Value).CompareTo(Rank(b.Value))
                                : a.Key.CompareTo(b.Key)
                    );
                    _sections.Clear();
                    sorted.ForEach(p => _sections.Add(p.Value));
                    _changed = true;
                }
            }
        }

        private Section MadeSection(string name)
        {
            var head = new Record("SECTION", 0) { Made = true };
            head.Tags.Add(NewTag(0, "SECTION", 0));
            head.Tags.Add(NewTag(2, name, 0));
            var section = new Section(name, head);
            int at = 0;

            while (
                at < _sections.Count
                && Array.IndexOf(Order, _sections[at].Name) >= 0
                && Array.IndexOf(Order, _sections[at].Name) < Array.IndexOf(Order, name)
            )
            {
                at++;
            }

            _sections.Insert(at, section);
            return section;
        }

        #endregion

        #region Numbers

        /// <summary>Whether a group code holds a number: 1 a real, 2 a whole number, 0 not, as the DXF reference types them.</summary>
        internal static int NumberKind(int code)
        {
            if (
                (code >= 10 && code <= 59)
                || (code >= 110 && code <= 149)
                || (code >= 210 && code <= 239)
                || (code >= 460 && code <= 469)
                || (code >= 1010 && code <= 1059)
            )
            {
                return 1;
            }

            return
                (code >= 60 && code <= 79)
                || (code >= 90 && code <= 99)
                || (code >= 160 && code <= 179)
                || (code >= 270 && code <= 299)
                || (code >= 370 && code <= 389)
                || (code >= 400 && code <= 409)
                || (code >= 420 && code <= 429)
                || (code >= 440 && code <= 459)
                || (code >= 1060 && code <= 1071)
                ? 2
                : 0;
        }

        /// <summary>
        /// Whether bytes are plainly a number of the kind, without reading it: a sign, digits, and for a real one point; one with
        /// an exponent, or anything else, is read by <see cref="Classify"/>.
        /// </summary>
        internal static bool IsPlainNumber(byte[] bytes, int start, int end, bool real)
        {
            while (start < end && (bytes[start] == ' ' || bytes[start] == '\t'))
            {
                start++;
            }

            while (end > start && (bytes[end - 1] == ' ' || bytes[end - 1] == '\t'))
            {
                end--;
            }

            if (start < end && (bytes[start] == '-' || bytes[start] == '+'))
            {
                start++;
            }

            int digits = 0;
            int significant = 0;
            bool point = false;

            for (int i = start; i < end; i++)
            {
                byte c = bytes[i];

                if (c >= '0' && c <= '9')
                {
                    digits++;

                    if (!point && (c != '0' || significant > 0))
                    {
                        significant++;
                    }
                }
                else if (c == '.' && real && !point)
                {
                    point = true;
                }
                else
                {
                    return false;
                }
            }

            return digits > 0 && significant <= (real ? 300 : 18);
        }

        /// <summary>
        /// Reads the value of a group of a number: 0 where it is one, 1 where it is no number, given the number it holds as C's
        /// <c>strtod</c> finds one in it, as ezdxf recovers it, or nought; 2 where it is not finite (NaN, an infinity, or too
        /// large for a double), given nought.
        /// </summary>
        internal static int Classify(string text, bool real, out string value)
        {
            string trimmed = text.Trim();
            value = "0";

            if (
                real
                    ? Numbers.TryRead(trimmed, out double read)
                    : long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
            )
            {
                value = trimmed;
                return 0;
            }

            string upper = trimmed.ToUpperInvariant();

            if (
                real
                && (
                    upper.Contains("NAN")
                    || upper.Contains("INF")
                    || upper.Contains("#IND")
                    || IsNumberText(trimmed)
                    || IsPlainRealShape(trimmed)
                )
            )
            {
                return 2;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsDigit(trimmed[i]) && trimmed[i] < 128)
                {
                    int from = i > 0 && (trimmed[i - 1] == '-' || trimmed[i - 1] == '+') ? i - 1 : i;
                    int to = i;

                    while (
                        to < trimmed.Length
                        && (
                            (trimmed[to] >= '0' && trimmed[to] <= '9')
                            || (real && trimmed[to] == '.' && trimmed.IndexOf('.', from, to - from) < 0)
                        )
                    )
                    {
                        to++;
                    }

                    string found = trimmed.Substring(from, to - from);

                    if (
                        real
                            ? Numbers.TryRead(found, out _)
                            : long.TryParse(found, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
                    )
                    {
                        value = found;
                    }

                    break;
                }
            }

            return 1;
        }

        /// <summary>Whether a text has the plain sign/digits/optional-point shape of a real number that overflowed <see cref="double"/>.</summary>
        private static bool IsPlainRealShape(string text)
        {
            int start = 0;

            if (start < text.Length && (text[start] == '-' || text[start] == '+'))
            {
                start++;
            }

            int digits = 0;
            bool point = false;

            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];

                if (c >= '0' && c <= '9')
                {
                    digits++;
                }
                else if (c == '.' && !point)
                {
                    point = true;
                }
                else
                {
                    return false;
                }
            }

            return digits > 0;
        }

        /// <summary>Whether a text is written as a number with an exponent, one that <see cref="Numbers.TryRead"/> refuses only as too large.</summary>
        private static bool IsNumberText(string text)
        {
            int e = text.IndexOfAny(new[] { 'e', 'E' });

            if (e <= 0 || e == text.Length - 1)
            {
                return false;
            }

            byte[] mantissa = Encoding.ASCII.GetBytes(text.Substring(0, e));
            byte[] exponent = Encoding.ASCII.GetBytes(text.Substring(e + 1));
            return IsPlainNumber(mantissa, 0, mantissa.Length, true)
                && IsPlainNumber(exponent, 0, exponent.Length, false);
        }

        /// <summary>
        /// The count a record keeps of its own parts, where it is not the number of them: of a LWPOLYLINE its group 90 against
        /// its vertices (group 10), of a HATCH its group 91 against its boundary paths (each opened by a group 92 before the
        /// style, group 75). The index among the groups given and the number it should hold; -1 where the count is right.
        /// </summary>
        internal static int WrongCount(
            string type,
            IReadOnlyList<int> codes,
            IReadOnlyList<string> values,
            out int should
        )
        {
            should = 0;
            int countCode =
                type == "LWPOLYLINE" ? 90
                : type == "HATCH" ? 91
                : 0;
            int at = -1;

            for (int i = 0; i < codes.Count && countCode != 0; i++)
            {
                if (at < 0 && codes[i] == countCode)
                {
                    at = i;
                }
                else if (type == "LWPOLYLINE" && codes[i] == 10)
                {
                    should++;
                }
                else if (type == "HATCH" && at >= 0 && codes[i] == 75)
                {
                    break;
                }
                else if (type == "HATCH" && at >= 0 && codes[i] == 92)
                {
                    should++;
                }
            }

            return
                at >= 0
                && (
                    !int.TryParse(
                        values[at].Trim(),
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture,
                        out int given
                    )
                    || given != should
                )
                ? at
                : -1;
        }

        /// <summary>
        /// Reads every number of the records of HEADER, TABLES, BLOCKS, ENTITIES and OBJECTS: one that is no number given the
        /// number it holds or nought; one not finite gives nought, and an entity holding one is left out, a POLYLINE or an INSERT
        /// with its vertices or attributes, a vertex or an attribute alone; then the counts of LWPOLYLINE and HATCH set right.
        /// </summary>
        private void CheckValues()
        {
            foreach (Section section in _sections)
            {
                if (Array.IndexOf(Order, section.Name) < 0 || section.Name == "CLASSES")
                {
                    continue;
                }

                bool drawing = section.Name == "BLOCKS" || section.Name == "ENTITIES";
                CheckRecord(section.Head, false);

                for (int r = 0; r < section.Records.Count; r++)
                {
                    Record record = section.Records[r];
                    _steps?.At(_step++, r, section.Records.Count);
                    if (!CheckRecord(record, drawing && record.Type != "BLOCK" && record.Type != "ENDBLK"))
                    {
                        continue;
                    }

                    int last = r;

                    if (record.Type == "POLYLINE" || record.Type == "INSERT")
                    {
                        string part = record.Type == "POLYLINE" ? "VERTEX" : "ATTRIB";

                        while (last + 1 < section.Records.Count && section.Records[last + 1].Type == part)
                        {
                            last++;
                        }

                        if (last + 1 < section.Records.Count && section.Records[last + 1].Type == "SEQEND")
                        {
                            last++;
                        }
                    }

                    if (_fix)
                    {
                        section.Records.RemoveRange(r, last - r + 1);
                        r--;
                    }
                }
            }
        }

        // A VERTEX, an ATTRIB or a SEQEND that follows no entity it is a part of, which a damage that took the POLYLINE or
        // the INSERT leaves: AutoCAD 2021 aborts on opening such a file, RECOVER too, so they are left out.
        private void CheckParts()
        {
            foreach (Section section in _sections)
            {
                if (section.Name != "BLOCKS" && section.Name != "ENTITIES")
                {
                    continue;
                }

                string head = null;
                string last = null;
                var kept = new List<Record>(section.Records.Count);

                foreach (Record record in section.Records)
                {
                    _steps?.At(_step++, kept.Count, section.Records.Count);
                    bool part = record.Type == "VERTEX" || record.Type == "ATTRIB" || record.Type == "SEQEND";
                    bool follows =
                        record.Type == "VERTEX" ? head == "POLYLINE"
                        : record.Type == "ATTRIB" ? head == "INSERT"
                        : head != null;

                    if (part && !follows)
                    {
                        string handle = Value(record, 5);
                        Report(
                            DxfRepairKind.SectionStructure,
                            "The "
                                + record.Type
                                + " on line "
                                + Number(record.Line)
                                + " follows no entity it is a part of",
                            "it was left out",
                            record.Line,
                            handle,
                            !_inPlace,
                            DxfRepairAction.Erased,
                            record.Type
                        );

                        if (_fix && !_inPlace)
                        {
                            _changed = true;
                            continue;
                        }
                    }

                    // A second ENDBLK after a block's own: AutoCAD 2021 aborts on such a file written again.
                    if (record.Type == "ENDBLK" && last == "ENDBLK")
                    {
                        Report(
                            DxfRepairKind.SectionStructure,
                            "The ENDBLK on line " + Number(record.Line) + " closes no block",
                            "it was left out",
                            record.Line,
                            Value(record, 5),
                            !_inPlace,
                            DxfRepairAction.Erased,
                            record.Type
                        );

                        if (_fix && !_inPlace)
                        {
                            _changed = true;
                            continue;
                        }
                    }

                    last = record.Type;
                    head =
                        record.Type == "POLYLINE" || record.Type == "INSERT" ? record.Type
                        : part && follows && record.Type != "SEQEND" ? head
                        : null;
                    kept.Add(record);
                }

                section.Records.Clear();
                section.Records.AddRange(kept);
            }
        }

        /// <summary>Reads the numbers of a record and sets them right; true where it is an entity holding a number not finite, to be left out.</summary>
        private bool CheckRecord(Record record, bool entity)
        {
            string handle = record.Type == "SECTION" ? null : Value(record, record.Type == "DIMSTYLE" ? 105 : 5);
            string name =
                record.Type == "SECTION" ? "header" : record.Type + (handle != null ? " " + handle : string.Empty);

            for (int i = 1; i < record.Tags.Count; i++)
            {
                int tag = record.Tags[i];
                Tag t = _tags[tag];
                int kind = NumberKind(t.Code);

                if (kind == 0 || (!_own.ContainsKey(tag) && IsPlainNumber(_bytes, t.Start, t.End, kind == 1)))
                {
                    continue;
                }

                string text = Text(tag);
                int verdict = Classify(text, kind == 1, out string value);

                if (verdict == 2 && entity)
                {
                    Report(
                        DxfRepairKind.NonFiniteNumber,
                        "The "
                            + name
                            + " on line "
                            + Number(record.Line)
                            + " has a number that is not finite, "
                            + Said(text)
                            + " in its group "
                            + Number(t.Code),
                        "it was left out"
                            + (
                                record.Type == "POLYLINE" ? " with its vertices"
                                : record.Type == "INSERT" ? " with its attributes"
                                : string.Empty
                            ),
                        t.Line,
                        handle,
                        true,
                        DxfRepairAction.Erased,
                        record.Type
                    );
                    _changed = true;
                    return true;
                }

                if (verdict != 0)
                {
                    Report(
                        verdict == 2 ? DxfRepairKind.NonFiniteNumber : DxfRepairKind.BadNumber,
                        "The group "
                            + Number(t.Code)
                            + " of the "
                            + name
                            + " on line "
                            + Number(t.Line)
                            + " is "
                            + (verdict == 2 ? "not a finite number, " : "no number, ")
                            + Said(text),
                        "it was read as " + value,
                        t.Line,
                        handle,
                        true,
                        DxfRepairAction.Fixed,
                        record.Type == "SECTION" ? null : record.Type
                    );
                    SetValue(tag, value);
                }
            }

            if (record.Type == "LWPOLYLINE" || record.Type == "HATCH")
            {
                var codes = new List<int>(record.Tags.Count);
                var values = new List<string>(record.Tags.Count);

                for (int i = 1; i < record.Tags.Count; i++)
                {
                    codes.Add(_tags[record.Tags[i]].Code);
                    values.Add(
                        _tags[record.Tags[i]].Code == 90 || _tags[record.Tags[i]].Code == 91
                            ? Text(record.Tags[i])
                            : null
                    );
                }

                int at = WrongCount(record.Type, codes, values, out int should);

                if (at >= 0)
                {
                    int tag = record.Tags[at + 1];
                    Report(
                        record.Type == "HATCH" ? DxfRepairKind.WrongLoopCount : DxfRepairKind.WrongVertexCount,
                        "The "
                            + name
                            + " on line "
                            + Number(record.Line)
                            + " counts "
                            + Text(tag).Trim()
                            + (record.Type == "HATCH" ? " boundary paths and has " : " vertices and has ")
                            + Number(should),
                        "the count was set to " + Number(should),
                        _tags[tag].Line,
                        handle,
                        true,
                        DxfRepairAction.Fixed,
                        record.Type
                    );
                    SetValue(tag, Number(should));
                }
            }

            return false;
        }

        #endregion

        #region Handles and owners

        /// <summary>
        /// Reads the handles of the records of TABLES, BLOCKS, ENTITIES and OBJECTS: one that two records have is given to the
        /// first and a new one to the later, the records the later owns pointed at it after (<see cref="CheckOwners"/>); a record
        /// of a file of R13 or later with none, or one not hexadecimal, given a new one after its group 0.
        /// </summary>
        private void CheckHandles()
        {
            var records = new List<Record>();

            foreach (Section section in _sections)
            {
                if (
                    section.Name == "TABLES"
                    || section.Name == "BLOCKS"
                    || section.Name == "ENTITIES"
                    || section.Name == "OBJECTS"
                )
                {
                    records.AddRange(section.Records.FindAll(r => r.Type != "ENDTAB"));
                }
            }

            ulong most = 0;
            var tags = new int[records.Count];

            for (int i = 0; i < records.Count; i++)
            {
                Record record = records[i];
                _steps?.At(i, i, records.Count * 2L);
                tags[i] = Find(record, record.Type == "DIMSTYLE" ? 105 : 5, true);

                // A handle beyond what a DWG has room to count past is taken as none.
                if (
                    tags[i] >= 0
                    && TryHex(Text(tags[i]), out ulong handle)
                    && handle != 0
                    && handle <= Dwg.DwgFileWriter.LastHandle
                )
                {
                    record.Handle = handle;
                    most = Math.Max(most, handle);
                    _usedHandles.Add(handle);
                }
            }

            _handles = _markers || most > 0;
            ulong seed =
                TryHex(HeaderValue("$HANDSEED", 5, out _) ?? string.Empty, out ulong given)
                && given <= Dwg.DwgFileWriter.LastHandle
                    ? given
                    : 0;
            _most = most;
            _next = most < ulong.MaxValue ? Math.Max(most + 1, Math.Max(seed, 1)) : 0;

            for (int i = 0; i < records.Count; i++)
            {
                Record record = records[i];
                _steps?.At(i, records.Count + (long)i, records.Count * 2L);
                string name = record.Type + " on line " + Number(record.Line);

                if (record.Handle != 0 && Handles.Add(record.Handle))
                {
                    continue;
                }

                if (record.Handle != 0)
                {
                    ulong old = record.Handle;
                    record.Handle = NextHandle();
                    _renamed[record] = old;
                    string assigned = Hex(record.Handle);

                    if (_fix)
                    {
                        Handles.Add(record.Handle);

                        if (_inPlace && record.SectionIndex >= 0)
                        {
                            RecordEdit edit = EditFor(record);
                            edit.HandleCode = record.Type == "DIMSTYLE" ? 105 : 5;
                            edit.NewHandle = assigned;
                            edit.Repairs.Add(_repairs.Count);
                        }
                    }

                    Report(
                        DxfRepairKind.DuplicateHandle,
                        "The handle " + Hex(old) + " of the " + name + " is that of a record before it",
                        "it was given the handle " + assigned,
                        record.Line,
                        Hex(old),
                        true,
                        DxfRepairAction.Fixed,
                        record.Type,
                        _fix ? assigned : null
                    );
                    SetValue(tags[i], assigned);
                    continue;
                }

                bool beyond =
                    tags[i] >= 0 && TryHex(Text(tags[i]), out ulong large) && large > Dwg.DwgFileWriter.LastHandle;

                if (!_markers && !beyond)
                {
                    continue;
                }

                record.Handle = NextHandle();
                string givenHandle = Hex(record.Handle);

                if (_fix)
                {
                    Handles.Add(record.Handle);

                    if (_inPlace && record.SectionIndex >= 0)
                    {
                        RecordEdit edit = EditFor(record);
                        edit.HandleCode = record.Type == "DIMSTYLE" ? 105 : 5;
                        edit.NewHandle = givenHandle;
                        edit.Repairs.Add(_repairs.Count);
                    }
                }
                Report(
                    DxfRepairKind.MissingHandle,
                    "The "
                        + name
                        + (
                            beyond
                                ? " has the handle "
                                    + Text(tags[i]).Trim()
                                    + ", which leaves no room for the handles a DWG needs"
                            : tags[i] >= 0 ? " has a handle that is not hexadecimal, " + Said(Text(tags[i]))
                            : " has no handle"
                        ),
                    "it was given the handle " + givenHandle,
                    record.Line,
                    null,
                    true,
                    DxfRepairAction.Fixed,
                    record.Type,
                    _fix ? givenHandle : null
                );

                if (tags[i] >= 0)
                {
                    SetValue(tags[i], givenHandle);
                }
                else
                {
                    record.Tags.Insert(1, NewTag(record.Type == "DIMSTYLE" ? 105 : 5, givenHandle, record.Line));
                    _changed = true;
                }
            }
        }

        /// <summary>
        /// Writes the ENDBLK of a BLOCK that has none before the next BLOCK or the end of its section, and the SEQEND of a POLYLINE,
        /// or of an INSERT with attributes (66 of 1), that has none after its vertices or attributes; each on the layer of what it
        /// closes, with a handle of its own where the file gives handles.
        /// </summary>
        private void CloseBlocks()
        {
            foreach (Section section in _sections)
            {
                if (section.Name != "BLOCKS" && section.Name != "ENTITIES")
                {
                    continue;
                }

                List<Record> records = section.Records;
                Record block = null;

                for (int r = 0; r <= records.Count; r++)
                {
                    Record record = r < records.Count ? records[r] : null;
                    _steps?.At(_step++, r, records.Count);

                    if (section.Name == "BLOCKS" && (record == null || record.Type == "BLOCK") && block != null)
                    {
                        Report(
                            DxfRepairKind.MissingEndBlk,
                            "The BLOCK "
                                + (Value(block, 2) ?? string.Empty)
                                + " on line "
                                + Number(block.Line)
                                + " has no ENDBLK",
                            "one was written",
                            block.Line,
                            block.Handle != 0 ? Hex(block.Handle) : null,
                            !_inPlace,
                            DxfRepairAction.Fixed,
                            block.Type
                        );

                        if (!_inPlace)
                        {
                            int ownerTag = OwnerTag(block);
                            records.Insert(
                                r++,
                                Made("ENDBLK", block, ownerTag >= 0 ? Text(ownerTag).Trim() : null, "AcDbBlockEnd")
                            );
                            _changed = true;
                        }
                    }

                    if (record == null)
                    {
                        break;
                    }

                    block =
                        record.Type == "BLOCK" ? record
                        : record.Type == "ENDBLK" ? null
                        : block;
                    string part =
                        record.Type == "POLYLINE" ? "VERTEX"
                        : record.Type == "INSERT" && Value(record, 66) == "1" ? "ATTRIB"
                        : null;

                    if (part == null)
                    {
                        continue;
                    }

                    int next = r + 1;

                    while (next < records.Count && records[next].Type == part)
                    {
                        next++;
                    }

                    if (next >= records.Count || records[next].Type != "SEQEND")
                    {
                        Report(
                            DxfRepairKind.MissingSeqEnd,
                            "The "
                                + record.Type
                                + " on line "
                                + Number(record.Line)
                                + " has no SEQEND after its "
                                + (part == "VERTEX" ? "vertices" : "attributes"),
                            "one was written",
                            record.Line,
                            record.Handle != 0 ? Hex(record.Handle) : null,
                            !_inPlace,
                            DxfRepairAction.Fixed,
                            record.Type
                        );

                        if (!_inPlace)
                        {
                            records.Insert(
                                next,
                                Made("SEQEND", record, record.Handle != 0 ? Hex(record.Handle) : null, null)
                            );
                            _changed = true;
                        }
                    }

                    // On to the SEQEND, read next as a record of no parts.
                    r = next - 1;
                }
            }
        }

        /// <summary>A record written to close another: its handle, its owner and its layer, with the markers of a file of R13 or later.</summary>
        private Record Made(string type, Record of, string owner, string marker)
        {
            var made = new Record(type, of.Line) { Made = true };
            made.Tags.Add(NewTag(0, type, of.Line));

            if (_handles)
            {
                made.Handle = NextHandle();

                if (_fix)
                {
                    Handles.Add(made.Handle);
                }

                made.Tags.Add(NewTag(5, Hex(made.Handle), of.Line));
            }

            if (_markers && owner != null)
            {
                made.Tags.Add(NewTag(330, owner, of.Line));
            }

            if (_markers)
            {
                made.Tags.Add(NewTag(100, "AcDbEntity", of.Line));
            }

            int space = Find(of, 67);

            if (space >= 0 && Text(space).Trim() == "1")
            {
                made.Tags.Add(space);
            }

            int layer = Find(of, 8);
            made.Tags.Add(layer >= 0 ? layer : NewTag(8, "0", of.Line));

            if (_markers && marker != null)
            {
                made.Tags.Add(NewTag(100, marker, of.Line));
            }

            return made;
        }

        /// <summary>
        /// Reads the owner of each record (its group 330 before its first subclass marker, outside the lists in braces): one that
        /// names no record is set to the record that holds it, as the place of the record says (the table of an entry, the block
        /// of an entity, the polyline of a vertex), where the place says; and one that names a record given a new handle as a
        /// duplicate, by the handle that record had, is set to its new handle.
        /// </summary>
        private void CheckOwners()
        {
            if (!_markers)
            {
                return;
            }

            var blockRecords = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

            foreach (Section section in _sections)
            {
                foreach (Record record in section.Name == "TABLES" ? section.Records : new List<Record>())
                {
                    string name = record.Type == "BLOCK_RECORD" ? Value(record, 2) : null;

                    if (name != null && !blockRecords.ContainsKey(name))
                    {
                        blockRecords.Add(name, record);
                    }
                }
            }

            Record Block(string name)
            {
                name = name ?? string.Empty;
                name =
                    string.Equals(name, "$MODEL_SPACE", StringComparison.OrdinalIgnoreCase) ? "*Model_Space"
                    : string.Equals(name, "$PAPER_SPACE", StringComparison.OrdinalIgnoreCase) ? "*Paper_Space"
                    : name;
                return blockRecords.TryGetValue(name, out Record found) ? found : null;
            }

            // Read when a record first needs it; an audit of an open drawing goes by the place alone, as before.
            Dictionary<ulong, Record> holders = null;

            foreach (Section section in _sections)
            {
                Record holder = null;
                Record head = null;
                Record root = section.Name == "OBJECTS" && section.Records.Count > 0 ? section.Records[0] : null;

                foreach (Record record in section.Records)
                {
                    Record place = null;
                    _steps?.At(_step++, _step, Handles.Count);

                    if (section.Name == "TABLES")
                    {
                        holder =
                            record.Type == "TABLE" ? record
                            : record.Type == "ENDTAB" ? null
                            : holder;
                        place = record.Type == "TABLE" ? null : holder;
                    }
                    else if (
                        !_inPlace
                        && section.Name == "OBJECTS"
                        && record != root
                        && record.Handle != 0
                        && !HasGoodOwner(record)
                    )
                    {
                        // The named object dictionary, the first object, is owned by nothing; any other by what holds it.
                        (holders = holders ?? HardOwners()).TryGetValue(record.Handle, out place);
                    }
                    else if (section.Name == "BLOCKS" || section.Name == "ENTITIES")
                    {
                        holder = record.Type == "BLOCK" ? Block(Value(record, 2)) : holder;
                        bool follows =
                            head != null
                            && (record.Type == "VERTEX" || record.Type == "ATTRIB" || record.Type == "SEQEND");
                        place =
                            follows ? head
                            : section.Name == "BLOCKS" ? holder
                            : Block(Value(record, 67) == "1" ? "*Paper_Space" : "*Model_Space");
                        head =
                            record.Type == "POLYLINE" || record.Type == "INSERT" ? record
                            : follows && record.Type != "SEQEND" ? head
                            : null;
                    }

                    CheckOwner(record, place, section.Name == "TABLES" || section.Name == "OBJECTS");

                    if (section.Name == "BLOCKS" && record.Type == "ENDBLK")
                    {
                        holder = null;
                    }
                }
            }
        }

        /// <summary>The tag of the owner (group 330) of a record before its first subclass marker and outside 102 braces; -1 where it has none.</summary>
        private int OwnerTag(Record record)
        {
            int depth = 0;

            for (int i = 1; i < record.Tags.Count; i++)
            {
                Tag t = _tags[record.Tags[i]];

                if (t.Code == 100)
                {
                    break;
                }

                if (t.Code == 102)
                {
                    if (Text(record.Tags[i]).Trim().StartsWith("{", StringComparison.Ordinal))
                    {
                        depth++;
                    }
                    else if (depth > 0)
                    {
                        depth--;
                    }
                }
                else if (t.Code == 330 && depth == 0)
                {
                    return record.Tags[i];
                }
            }

            return -1;
        }

        // Of a table entry or an object (held), an owner that is no handle or nought is wrong too where the record that holds it
        // is known.
        private void CheckOwner(Record record, Record place, bool held)
        {
            int tag = OwnerTag(record);

            if (tag < 0)
            {
                return;
            }

            if ((!TryHex(Text(tag), out ulong owner) || owner == 0) && (_inPlace || !held || place == null))
            {
                return;
            }

            string name =
                record.Type
                + (record.Handle != 0 ? " " + Hex(record.Handle) : string.Empty)
                + " on line "
                + Number(record.Line);

            if (Handles.Contains(owner) || (_skippedHandles != null && _skippedHandles.Contains(owner)))
            {
                if (
                    place != null
                    && _renamed.TryGetValue(place, out ulong old)
                    && old == owner
                    && place.Handle != owner
                )
                {
                    Report(
                        DxfRepairKind.BadOwner,
                        "The "
                            + name
                            + " names as its owner the handle "
                            + Hex(old)
                            + ", which its "
                            + place.Type
                            + " shared with a record before it",
                        "it now names " + Hex(place.Handle) + ", the " + place.Type + "'s new handle",
                        record.Line,
                        record.Handle != 0 ? Hex(record.Handle) : null,
                        true,
                        DxfRepairAction.Fixed,
                        record.Type,
                        Hex(old)
                    );
                    SetValue(tag, Hex(place.Handle));

                    if (_fix && _inPlace && record.SectionIndex >= 0)
                    {
                        RecordEdit edit = EditFor(record);
                        edit.NewOwner = Hex(place.Handle);
                        edit.Repairs.Add(_repairs.Count - 1);
                    }
                }

                return;
            }

            bool known = place != null && place.Handle != 0;
            string badOwner = Text(tag).Trim();
            Report(
                DxfRepairKind.BadOwner,
                "The " + name + " names as its owner the handle " + badOwner + ", which no record has",
                known ? "it now names " + Hex(place.Handle) + ", its " + place.Type : null,
                record.Line,
                record.Handle != 0 ? Hex(record.Handle) : null,
                known,
                DxfRepairAction.Fixed,
                record.Type,
                badOwner
            );

            if (known)
            {
                SetValue(tag, Hex(place.Handle));

                if (_fix && _inPlace && record.SectionIndex >= 0)
                {
                    RecordEdit edit = EditFor(record);
                    edit.NewOwner = Hex(place.Handle);
                    edit.Repairs.Add(_repairs.Count - 1);
                }
            }
        }

        private bool HasGoodOwner(Record record)
        {
            int tag = OwnerTag(record);
            return tag < 0 || TryHex(Text(tag), out ulong owner) && Names(owner);
        }

        // The record that hard-owns each handle: the dictionary whose entry names it (350, 360), or the record whose extension
        // dictionary it is.
        private Dictionary<ulong, Record> HardOwners()
        {
            var owners = new Dictionary<ulong, Record>();

            foreach (Section section in _sections)
            {
                foreach (Record record in section.Records)
                {
                    _steps?.Check();
                    bool dictionary = record.Type == "DICTIONARY" || record.Type == "ACDBDICTIONARYWDFLT";
                    bool extension = false;

                    for (int i = 1; i < record.Tags.Count; i++)
                    {
                        int tag = record.Tags[i];
                        int code = _tags[tag].Code;

                        if (code == 102)
                        {
                            extension = Text(tag).Trim() == "{ACAD_XDICTIONARY";
                        }
                        else if (
                            (code == 360 && (extension || dictionary) || code == 350 && dictionary)
                            && TryHex(Text(tag), out ulong target)
                            && !owners.ContainsKey(target)
                        )
                        {
                            owners.Add(target, record);
                        }
                    }
                }
            }

            return owners;
        }

        private bool Names(ulong handle) =>
            Handles.Contains(handle) || (_skippedHandles != null && _skippedHandles.Contains(handle));

        // What a damage breaks among the records and AutoCAD's AUDIT finds in the drawing read of them: a handle of extended
        // data that names nothing, a HATCH that says it follows objects which do not know of it or are not there, and the nodes
        // of an evaluation graph given twice, which AutoCAD 2021 never ends opening where they are written to a DWG.
        private void CheckReferences()
        {
            if (!_markers)
            {
                return;
            }

            // An open drawing has its hatches and graphs as the library reads them; a handle of extended data that names
            // nothing stays in it, as in AutoCAD 2021's own samples, where its AUDIT finds it.
            if (_inPlace)
            {
                foreach (Section section in _sections)
                {
                    foreach (Record record in section.Records)
                    {
                        _steps?.At(_step++, _step, Handles.Count);
                        CheckExtendedData(record);
                    }
                }

                return;
            }

            var hatches = new List<Record>();

            foreach (Section section in _sections)
            {
                foreach (Record record in section.Records)
                {
                    _steps?.At(_step++, _step, Handles.Count);

                    if (
                        record.Type == "HATCH"
                        && (section.Name == "BLOCKS" || section.Name == "ENTITIES")
                        && Value(record, 71) != "0"
                    )
                    {
                        hatches.Add(record);
                    }
                    else if (record.Type == "ACAD_EVALUATION_GRAPH")
                    {
                        CheckGraph(record);
                    }

                    CheckExtendedData(record);
                }
            }

            if (hatches.Count == 0)
            {
                return;
            }

            var records = new Dictionary<ulong, Record>();

            foreach (Section section in _sections)
            {
                foreach (Record record in section.Records)
                {
                    if (record.Handle != 0 && !records.ContainsKey(record.Handle))
                    {
                        records.Add(record.Handle, record);
                    }
                }
            }

            hatches.ForEach(hatch =>
            {
                _steps?.Check();
                CheckAssociation(hatch, records);
            });
        }

        private void CheckExtendedData(Record record)
        {
            bool data = false;

            for (int i = 1; i < record.Tags.Count; i++)
            {
                int tag = record.Tags[i];
                int code = _tags[tag].Code;
                data |= code == 1001;

                if (code != 1005 || !data || TryHex(Text(tag), out ulong handle) && (handle == 0 || Names(handle)))
                {
                    continue;
                }

                string named = Text(tag).Trim();
                Report(
                    DxfRepairKind.BrokenExtendedDataHandle,
                    "The extended data of the "
                        + record.Type
                        + " on line "
                        + Number(record.Line)
                        + " names the handle "
                        + Said(named)
                        + ", which no record has",
                    "it was set to nought",
                    record.Line,
                    record.Handle != 0 ? Hex(record.Handle) : null,
                    true,
                    DxfRepairAction.Fixed,
                    record.Type,
                    named
                );

                if (_fix)
                {
                    SetValue(tag, "0");

                    if (_inPlace && record.SectionIndex >= 0)
                    {
                        RecordEdit edit = EditFor(record);
                        (edit.LostData ?? (edit.LostData = new HashSet<string>(StringComparer.Ordinal))).Add(named);
                        edit.Repairs.Add(_repairs.Count - 1);
                    }
                }
            }
        }

        // The boundary objects of an associative HATCH: the 330s that follow a count of them (97) in a loop.
        private void CheckAssociation(Record hatch, Dictionary<ulong, Record> records)
        {
            int associative = Find(hatch, 71);

            if (associative < 0 || Text(associative).Trim() == "0" || hatch.Handle == 0)
            {
                return;
            }

            var counts = new List<int>();
            var sources = new List<int>();
            bool counted = false;

            for (int i = 1; i < hatch.Tags.Count; i++)
            {
                int code = _tags[hatch.Tags[i]].Code;

                if (code == 97)
                {
                    counted = i + 1 < hatch.Tags.Count && _tags[hatch.Tags[i + 1]].Code == 330;

                    if (counted)
                    {
                        counts.Add(hatch.Tags[i]);
                    }
                }
                else if (code == 330 && counted)
                {
                    sources.Add(hatch.Tags[i]);
                }
                else
                {
                    counted = false;
                }
            }

            bool lost = sources.Exists(tag => !TryHex(Text(tag), out ulong handle) || handle == 0 || !Names(handle));

            if (lost)
            {
                Report(
                    DxfRepairKind.BrokenHatchAssociation,
                    "The HATCH on line " + Number(hatch.Line) + " follows a boundary object that is not there",
                    "it was made not associative",
                    hatch.Line,
                    Hex(hatch.Handle),
                    true,
                    DxfRepairAction.Fixed,
                    hatch.Type
                );

                if (_fix)
                {
                    SetValue(associative, "     0");
                    counts.ForEach(tag => SetValue(tag, "        0"));
                    var gone = new HashSet<int>(sources);
                    hatch.Tags.RemoveAll(gone.Contains);
                }

                return;
            }

            foreach (int tag in sources)
            {
                if (
                    TryHex(Text(tag), out ulong handle)
                    && records.TryGetValue(handle, out Record source)
                    && !HasReactor(source, hatch.Handle)
                )
                {
                    Report(
                        DxfRepairKind.BrokenHatchAssociation,
                        "The "
                            + source.Type
                            + " on line "
                            + Number(source.Line)
                            + " is a boundary of the HATCH "
                            + Hex(hatch.Handle)
                            + " and does not name it among its reactors",
                        "it was given the reactor",
                        source.Line,
                        Hex(source.Handle),
                        true,
                        DxfRepairAction.Fixed,
                        source.Type,
                        Hex(hatch.Handle)
                    );

                    if (_fix)
                    {
                        AddReactor(source, hatch.Handle);
                    }
                }
            }
        }

        // Where the brace that opens the persistent reactors of a record stands among its tags; -1 where it has none.
        private int Reactors(Record record) =>
            record.Tags.FindIndex(tag => _tags[tag].Code == 102 && Text(tag).Trim() == "{ACAD_REACTORS");

        private bool HasReactor(Record record, ulong handle)
        {
            int at = Reactors(record);

            for (int i = at + 1; at >= 0 && i < record.Tags.Count && _tags[record.Tags[i]].Code == 330; i++)
            {
                if (TryHex(Text(record.Tags[i]), out ulong named) && named == handle)
                {
                    return true;
                }
            }

            return false;
        }

        // The reactor written over an entry of the list that names nothing, or added to the list, or the list made after the
        // record's handle.
        private void AddReactor(Record record, ulong handle)
        {
            int line = record.Line;
            int at = Reactors(record);
            _changed = true;

            if (at < 0)
            {
                int after = record.Tags.FindIndex(tag => _tags[tag].Code == (record.Type == "DIMSTYLE" ? 105 : 5));
                record.Tags.InsertRange(
                    after + 1,
                    new[]
                    {
                        NewTag(102, "{ACAD_REACTORS", line),
                        NewTag(330, Hex(handle), line),
                        NewTag(102, "}", line),
                    }
                );
                return;
            }

            for (at++; at < record.Tags.Count && _tags[record.Tags[at]].Code == 330; at++)
            {
                if (!TryHex(Text(record.Tags[at]), out ulong named) || !Names(named))
                {
                    SetValue(record.Tags[at], Hex(handle));
                    return;
                }
            }

            record.Tags.Insert(at, NewTag(330, Hex(handle), line));
        }

        // A node is a 91 with its 93, 95 and 360; of two nodes of one number the later is kept, the earlier taken out with
        // whatever follows it up to the next, which is what a damage that doubled lines cut short.
        private void CheckGraph(Record graph)
        {
            var starts = new List<int>();

            for (int i = 1; i + 3 < graph.Tags.Count; i++)
            {
                if (
                    _tags[graph.Tags[i]].Code == 91
                    && _tags[graph.Tags[i + 1]].Code == 93
                    && _tags[graph.Tags[i + 2]].Code == 95
                    && _tags[graph.Tags[i + 3]].Code == 360
                )
                {
                    starts.Add(i);
                }
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            int twice = 0;

            for (int n = starts.Count - 1; n >= 0; n--)
            {
                if (seen.Add(Text(graph.Tags[starts[n]]).Trim()))
                {
                    continue;
                }

                twice++;

                if (_fix)
                {
                    // The last node is never one taken out: there is a next.
                    graph.Tags.RemoveRange(starts[n], starts[n + 1] - starts[n]);
                    _changed = true;
                }
            }

            if (twice > 0)
            {
                Report(
                    DxfRepairKind.SectionStructure,
                    "The evaluation graph on line "
                        + Number(graph.Line)
                        + " has "
                        + Number(twice)
                        + (twice == 1 ? " node" : " nodes")
                        + " given twice",
                    "the earlier of each two was left out",
                    graph.Line,
                    graph.Handle != 0 ? Hex(graph.Handle) : null,
                    true,
                    DxfRepairAction.Erased,
                    graph.Type
                );
            }
        }

        /// <summary>Sets <c>$HANDSEED</c> above every handle of the file, adding it to the header where it has none.</summary>
        private void CheckSeed()
        {
            Section header = _sections.Find(s => s.Name == "HEADER");

            if (!_handles || header == null)
            {
                return;
            }

            ulong most = 0;
            ulong seed = 0;

            foreach (ulong handle in Handles)
            {
                most = Math.Max(most, handle);
            }

            string given = HeaderValue("$HANDSEED", 5, out int tag);
            bool read = given != null && TryHex(given, out seed);

            ulong target = most < ulong.MaxValue ? most + 1 : ulong.MaxValue;
            MaxHandle = most;

            // A seed beyond what a DWG has room to count past is set anew, as one not above the handles is.
            bool beyond = read && seed > Dwg.DwgFileWriter.LastHandle + 0x80000000;

            if (read && !beyond && (seed > most || (most == ulong.MaxValue && seed == ulong.MaxValue)))
            {
                return;
            }

            // A seed above every handle the file had is raised above those the repairs gave without a word: it was right.
            if (!read || beyond || seed <= _most)
            {
                Report(
                    DxfRepairKind.HandseedTooLow,
                    given == null
                        ? "The header has no $HANDSEED"
                        : "The $HANDSEED "
                            + given
                            + (
                                beyond
                                    ? " of the header leaves no room for the handles a DWG needs"
                                    : " of the header is not above every handle of the file, the greatest " + Hex(_most)
                            ),
                    "it was set to " + Hex(target),
                    0,
                    null,
                    true,
                    DxfRepairAction.Fixed,
                    null,
                    given
                );
            }

            if (_fix && _inPlace)
            {
                NewHandseed = target;
            }

            if (tag >= 0)
            {
                SetValue(tag, Hex(target));
            }
            else
            {
                header.Head.Tags.Add(NewTag(9, "$HANDSEED", 0));
                header.Head.Tags.Add(NewTag(5, Hex(target), 0));
                _changed = true;
            }
        }

        /// <summary>Allocates the next unused handle without wrapping past <see cref="ulong.MaxValue"/>.</summary>
        private ulong NextHandle()
        {
            while (_next != 0)
            {
                ulong candidate = _next;
                _next = _next < ulong.MaxValue ? _next + 1 : 0;

                if (_usedHandles.Add(candidate))
                {
                    return candidate;
                }
            }

            while (!_usedHandles.Add(_fallbackHandle))
            {
                _fallbackHandle++;
            }

            return _fallbackHandle++;
        }

        /// <summary>The value of the first group of a code after a variable of the header; null where there is none.</summary>
        private string HeaderValue(string variable, int code, out int tag)
        {
            tag = -1;
            Section header = _sections.Find(s => s.Name == "HEADER");
            List<int> tags = header?.Head.Tags ?? new List<int>();

            for (int i = 0; i + 1 < tags.Count; i++)
            {
                if (_tags[tags[i]].Code == 9 && Text(tags[i]).Trim() == variable)
                {
                    for (int k = i + 1; k < tags.Count && _tags[tags[k]].Code != 9; k++)
                    {
                        if (_tags[tags[k]].Code == code)
                        {
                            tag = tags[k];
                            return Text(tag).Trim();
                        }
                    }
                }
            }

            return null;
        }

        internal static bool TryHex(string text, out ulong value)
        {
            value = 0;
            text = text.Trim();

            if (text.Length == 0 || text.Length > 16)
            {
                return false;
            }

            return ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        }

        #endregion

        #region Writing

        /// <summary>Writes the file again: the mark of UTF-8 where it had one, each section with its records, ENDSEC after each and EOF at the end, every line ended as the file ended them.</summary>
        private void Write()
        {
            var output = new MemoryStream(_length + 1024);
            byte[] end = _crlf ? new[] { (byte)'\r', (byte)'\n' } : new[] { (byte)'\n' };
            output.Write(_bytes, 0, _start);

            void Pair(int code, int tag, byte[] value)
            {
                string written = _padded
                    ? code.ToString(CultureInfo.InvariantCulture).PadLeft(3)
                    : code.ToString(CultureInfo.InvariantCulture);
                byte[] codeBytes = Encoding.ASCII.GetBytes(written);
                output.Write(codeBytes, 0, codeBytes.Length);
                output.Write(end, 0, end.Length);

                if (value != null)
                {
                    output.Write(value, 0, value.Length);
                }
                else if (_own.TryGetValue(tag, out byte[] own))
                {
                    output.Write(own, 0, own.Length);
                }
                else
                {
                    output.Write(_bytes, _tags[tag].Start, _tags[tag].End - _tags[tag].Start);
                }

                output.Write(end, 0, end.Length);
            }

            void Records(Record record)
            {
                _steps?.At(_step++, output.Length, _length);

                foreach (int tag in record.Tags)
                {
                    Pair(_tags[tag].Code, tag, null);
                }
            }

            foreach (Section section in _sections)
            {
                Records(section.Head);
                section.Records.ForEach(Records);
                Pair(0, -1, Encoding.ASCII.GetBytes("ENDSEC"));
            }

            Pair(0, -1, Encoding.ASCII.GetBytes("EOF"));
            Bytes = output.GetBuffer();
            Length = (int)output.Length;
        }

        /// <summary>
        /// The file with no section but ENTITIES, every other record left out, for a file that could not be read after the
        /// repairs; empty where there is none.
        /// </summary>
        internal byte[] EntitiesOnly(out int length)
        {
            _sections.RemoveAll(s => s.Name != "ENTITIES");

            if (_sections.Count == 0)
            {
                MadeSection("ENTITIES");
            }

            Write();
            length = Length;
            return Bytes;
        }

        /// <summary>The file with the code page its header names set to ANSI_1252, for a page the reader refuses.</summary>
        internal bool WithoutCodePage()
        {
            HeaderValue("$DWGCODEPAGE", 3, out int tag);

            if (tag < 0)
            {
                return false;
            }

            SetValue(tag, "ANSI_1252");
            Write();
            return true;
        }

        #endregion
    }
}
