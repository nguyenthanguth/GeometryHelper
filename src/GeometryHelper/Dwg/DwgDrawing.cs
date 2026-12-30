using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// A DXF file taken apart for the DWG writer: its header variables, its classes, its tables with their records, its
    /// blocks with their entities, its entities and its objects, each a <see cref="DwgRecord"/>, with the indexes the
    /// encoders look things up in: every record by handle, the records of each table by name, the entities each block
    /// owns. Nothing follows the order of a dictionary: lists keep the order of the file.
    /// </summary>
    internal sealed partial class DwgDrawing
    {
        private readonly Dictionary<string, List<KeyValuePair<int, string>>> _header = new Dictionary<
            string,
            List<KeyValuePair<int, string>>
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, ulong>> _names = new Dictionary<
            string,
            Dictionary<string, ulong>
        >(StringComparer.Ordinal);

        private DwgDrawing() { }

        /// <summary>
        /// The description of a drawing template, as AutoCAD's Template Options writes it into the file's AcDb:Template
        /// section before MEASUREMENT; null or empty for none.
        /// </summary>
        public string TemplateDescription { get; set; }

        /// <summary>The header variables in the order of the file, each by its name without the dollar sign.</summary>
        public readonly List<string> HeaderNames = new List<string>();

        /// <summary>
        /// The custom properties of the drawing, each the value of a <c>$CUSTOMPROPERTYTAG</c> and of the <c>$CUSTOMPROPERTY</c> after it, in
        /// the order of the header, where one may be given many times: the section <c>AcDb:SummaryInfo</c> holds them.
        /// </summary>
        public readonly List<KeyValuePair<string, string>> CustomProperties = new List<KeyValuePair<string, string>>();

        /// <summary>The extents the DWG read gives its MTEXTs, by handle; null for none.</summary>
        public Dictionary<ulong, DwgMTextSize> MTextSizes { get; set; }

        /// <summary>Measures anew the MTEXT of a handle, or gives noughts.</summary>
        public Func<ulong, (double Width, double Height)> MeasureMText { get; set; }

        /// <summary>The look of each text style now, by its handle (<see cref="DwgMTextSize.Looks"/>); null where not asked.</summary>
        public Dictionary<ulong, string> TextStyleLooks { get; set; }

        /// <summary>The columns of the MTEXT of a handle now (<see cref="DwgMTextSize.ColumnsOf"/>); null where not asked.</summary>
        public Func<ulong, string> ColumnsOfMText { get; set; }

        /// <summary>The classes, records of type CLASS, in the order of the file.</summary>
        public readonly List<DwgRecord> Classes = new List<DwgRecord>();

        /// <summary>The TABLE records in the order of the file, each with its <see cref="DwgRecord.Records"/>.</summary>
        public readonly List<DwgRecord> Tables = new List<DwgRecord>();

        /// <summary>The BLOCK records of the BLOCKS section, each with its <see cref="DwgRecord.Entities"/>, the ENDBLK last.</summary>
        public readonly List<DwgRecord> Blocks = new List<DwgRecord>();

        /// <summary>The entities of the ENTITIES section, the vertices, attributes and SEQEND under their owners.</summary>
        public readonly List<DwgRecord> Entities = new List<DwgRecord>();

        /// <summary>The records of the OBJECTS section, in the order of the file.</summary>
        public readonly List<DwgRecord> Objects = new List<DwgRecord>();

        /// <summary>Every record that has a handle, by handle; the first of a handle written twice.</summary>
        public readonly Dictionary<ulong, DwgRecord> ByHandle = new Dictionary<ulong, DwgRecord>();

        /// <summary>The records with handles in the order they were met.</summary>
        public readonly List<DwgRecord> All = new List<DwgRecord>();

        /// <summary>
        /// How many records of each type have no handle (a CLASS and an ENDTAB never have): the DWG cannot name them, so they
        /// are not in <see cref="All"/> and the writer leaves them out.
        /// </summary>
        public readonly SortedDictionary<string, int> WithoutHandle = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );

        /// <summary>The entities each block record owns, in order, by the handle of the block record; the BLOCK and ENDBLK not among them.</summary>
        public readonly Dictionary<ulong, List<DwgRecord>> Owned = new Dictionary<ulong, List<DwgRecord>>();

        /// <summary>Of each block record, its BLOCK and its ENDBLK.</summary>
        public readonly Dictionary<ulong, DwgRecord[]> BlockEnds = new Dictionary<ulong, DwgRecord[]>();

        /// <summary>
        /// The ACIS data of the section ACDSDATA, in the order of the file: of each ACDSRECORD the handle of its entity
        /// (320) and its SAB bytes (94 and 310), the first of a handle given twice.
        /// </summary>
        public readonly List<KeyValuePair<ulong, byte[]>> AcisData = new List<KeyValuePair<ulong, byte[]>>();

        /// <summary>What the conversion to the version written left out, counted by type; null where nothing was converted.</summary>
        public IDictionary<string, int> LeftByVersion;

        /// <summary>
        /// The picture of the section THUMBNAILIMAGE, a bitmap of Windows without its file header or a PNG file, which the
        /// writer keeps as the preview of the DWG; null where the file has none.
        /// </summary>
        public byte[] Thumbnail { get; private set; }

        /// <summary>
        /// The true-colour (or colour-book) value of <c>CECOLOR</c> to write into R2004+ DWG header <c>CMC</c>;
        /// null where <c>CECOLOR</c> is an index colour.
        /// </summary>
        internal DxfColor CurrentTrueColor;

        /// <summary>The <c>ISOLINES</c> of the DWG the drawing was opened from, for a header that gives none; null for none.</summary>
        internal int? Isolines;

        /// <summary>The version the file names, <c>$ACADVER</c>.</summary>
        public string Version => HeaderText("ACADVER", "AC1032");

        /// <summary>
        /// Takes apart the text of a DXF file: pairs of lines, a group code and a value. Throws
        /// <see cref="FormatException"/> where a group code is not a number.
        /// </summary>
        public static DwgDrawing Parse(string text) => Parse(text, null);

        /// <summary>
        /// Takes apart the text of a DXF file as <see cref="Parse(string)"/>, how far it has got told to
        /// <paramref name="progress"/> (null for none): the lines read to 0.50 of the whole, the owners linked to 0.55.
        /// </summary>
        public static DwgDrawing Parse(string text, ProgressSteps progress)
        {
            int source = SourceOf(text);
            return Parse(text, progress, source > 0 && source < 1021);
        }

        internal static DwgDrawing Parse(string text, ProgressSteps progress, bool decodeEscapes)
        {
            var builder = new Builder(decodeEscapes);
            int at = text.Length > 0 && text[0] == '﻿' ? 1 : 0;
            int count = 0;
            progress?.Stage(0.0, 0.50);

            while (at < text.Length)
            {
                if ((count++ & 4095) == 0)
                {
                    progress?.Report(at, text.Length);
                }

                string codeLine = Line(text, ref at);

                if (at >= text.Length && codeLine.Trim().Length == 0)
                {
                    break;
                }

                if (!int.TryParse(codeLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    throw new FormatException(
                        "The DXF text has a group code that is not a number: " + codeLine.Trim() + "."
                    );
                }

                builder.Add(code, Line(text, ref at));
            }

            return builder.Finish(progress);
        }

        /// <summary>
        /// Takes apart a <see cref="DxfFile"/> straight from its byte slices without building a whole-file DXF string.
        /// </summary>
        internal static DwgDrawing Parse(DxfFile file, ProgressSteps progress)
        {
            int source = DxfVersions.Number(file.CurrentVersion());
            var builder = new Builder(source > 0 && source < 1021);
            int count = 0;
            progress?.Stage(0.0, 0.50);

            file.ReadGroups(
                (code, value, read, total) =>
                {
                    if ((count++ & 4095) == 0)
                    {
                        progress?.Report(read, total);
                    }

                    builder.Add(code, value);
                    return true;
                },
                out _
            );

            return builder.Finish(progress);
        }

        /// <summary>
        /// Converts a <see cref="DxfFile"/> to <paramref name="target"/> and takes the converted groups apart directly,
        /// without building a whole-file DXF string on input or output.
        /// </summary>
        internal static DwgDrawing ParseConverted(DxfFile file, int target, IList<string> told, ProgressSteps progress)
        {
            // Escapes (\U+XXXX, \M+...) come from the source file when it is R2004 (1018) or older, not from the target version.
            int source = DxfVersions.Number(file.CurrentVersion());
            var builder = new Builder(source > 0 && source < 1021);
            var left = new Dictionary<string, int>(StringComparer.Ordinal);
            DxfVersionConverter.ConvertGroups(file, target, told, progress, builder.Add, left);
            DwgDrawing drawing = builder.Finish(progress);
            drawing.LeftByVersion = left;
            return drawing;
        }

        /// <summary>
        /// The version number a DXF text names in its header (<c>$ACADVER</c>), 1015 for AC1015; -1 where it names none.
        /// Used both to decide version conversion and to decode <c>\U+XXXX</c>/<c>\M+...</c> escapes for R2004 and earlier.
        /// </summary>
        internal static int SourceOf(string text)
        {
            if (text.IndexOf("$ACADVER", StringComparison.Ordinal) < 0)
            {
                return -1;
            }

            int at = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

            while (at < text.Length)
            {
                string codeLine = Line(text, ref at);

                if (at >= text.Length && codeLine.Trim().Length == 0)
                {
                    return -1;
                }

                if (!int.TryParse(codeLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    return -1;
                }

                string value = Line(text, ref at);

                if (code == 9 && value.Trim() == "$ACADVER")
                {
                    if (at >= text.Length)
                    {
                        return -1;
                    }

                    string nextCode = Line(text, ref at);

                    if (
                        !int.TryParse(
                            nextCode.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int verCode
                        )
                        || verCode != 1
                    )
                    {
                        return -1;
                    }

                    return DxfVersions.Number(Line(text, ref at));
                }
            }

            return -1;
        }

        private static string Line(string text, ref int at)
        {
            int end = text.IndexOf('\n', at);

            if (end < 0)
            {
                end = text.Length;
            }

            int stop = end > at && text[end - 1] == '\r' ? end - 1 : end;
            string line = text.Substring(at, stop - at);
            at = end + 1;
            return line;
        }

        /// <summary>
        /// Single-pass streaming builder of a <see cref="DwgDrawing"/> from (code, value) pairs: builds each section and
        /// record directly as pairs arrive without holding a whole-file list of groups.
        /// </summary>
        private sealed class Builder
        {
            private readonly DwgDrawing _drawing = new DwgDrawing();
            private readonly bool _decodeEscapes;
            private bool _expectSectionName;
            private string _section;
            private List<KeyValuePair<int, string>> _headerGroups;
            private string _headerVar;
            private string _customTag;
            private bool _inAcdsRecord;
            private ulong _acdsHandle;
            private int _acdsSize;
            private string _acdsProp;
            private List<byte> _acdsBytes;
            private readonly HashSet<ulong> _acdsHandles = new HashSet<ulong>();
            private int _thumbSize = -1;
            private List<byte> _thumbBytes;
            private DwgRecord _record;
            private DwgRecord _table;
            private DwgRecord _holder;
            private DwgRecord _block;
            private bool _inModelerGeometry;

            internal Builder(bool decodeEscapes)
            {
                _decodeEscapes = decodeEscapes;
            }

            internal void Add(int code, string value)
            {
                if (_decodeEscapes && value.IndexOf('\\') >= 0 && !(_inModelerGeometry && (code == 1 || code == 3)))
                {
                    value = DxfReader.Decode(value);
                }
                else if (!_decodeEscapes && value.IndexOf('\\') >= 0)
                {
                    // A DXF from R2007 holds a letter beyond U+FFFF as the escapes of its halves, a DWG as the letter:
                    // AutoCAD 2021 reads the escapes written into one as they stand.
                    value = DxfReader.JoinSurrogates(value);
                }

                if (code == 0)
                {
                    _inModelerGeometry = false;
                }
                else if (code == 100)
                {
                    _inModelerGeometry = value.Trim() == "AcDbModelerGeometry";
                }

                if (_expectSectionName)
                {
                    if (code == 999)
                    {
                        return;
                    }

                    _expectSectionName = false;
                    StartSection(value.Trim());
                    return;
                }

                if (_section == null)
                {
                    if (code == 0 && value.Trim() == "SECTION")
                    {
                        _expectSectionName = true;
                    }

                    return;
                }

                if (code == 0 && value.Trim() == "ENDSEC")
                {
                    EndSection();
                    return;
                }

                switch (_section)
                {
                    case "HEADER":
                        AddHeader(code, value);
                        break;
                    case "ACDSDATA":
                        AddAcisData(code, value);
                        break;
                    case "THUMBNAILIMAGE":
                        AddThumbnail(code, value);
                        break;
                    default:
                        AddRecordGroup(code, value);
                        break;
                }
            }

            internal DwgDrawing Finish(ProgressSteps progress)
            {
                if (_section != null)
                {
                    EndSection();
                }

                progress?.Stage(0.50, 0.55);

                foreach (DwgRecord entity in _drawing.Entities)
                {
                    _drawing.Own(entity.Owner, entity);
                }

                foreach (DwgRecord block in _drawing.Blocks)
                {
                    ulong owner = block.Owner;
                    _drawing.BlockEnds[owner] = new[]
                    {
                        block,
                        block.Entities.Count > 0 && block.Entities[block.Entities.Count - 1].Type == "ENDBLK"
                            ? block.Entities[block.Entities.Count - 1]
                            : null,
                    };

                    foreach (DwgRecord entity in block.Entities)
                    {
                        if (entity.Type != "ENDBLK")
                        {
                            _drawing.Own(owner, entity);
                        }
                    }
                }

                progress?.Report(1.0);
                return _drawing;
            }

            private void StartSection(string name)
            {
                _section = name;
                _headerGroups = null;
                _headerVar = null;
                _customTag = null;
                _inAcdsRecord = false;
                _acdsHandle = 0;
                _acdsSize = -1;
                _acdsBytes = null;
                _thumbSize = -1;
                _thumbBytes = name == "THUMBNAILIMAGE" ? new List<byte>() : null;
                _record = null;
                _table = null;
                _holder = null;
                _block = null;
            }

            private void EndSection()
            {
                if (_section == "ACDSDATA")
                {
                    FlushAcisRecord();
                }
                else if (_section == "THUMBNAILIMAGE")
                {
                    if (
                        _drawing.Thumbnail == null
                        && _thumbSize > 0
                        && _thumbBytes != null
                        && _thumbBytes.Count >= _thumbSize
                    )
                    {
                        _drawing.Thumbnail = _thumbBytes.GetRange(0, _thumbSize).ToArray();
                    }
                }
                else if (_section == "HEADER")
                {
                    FlushCustomTag();
                }
                else
                {
                    FlushRecord();
                }

                _section = null;
                _headerGroups = null;
                _headerVar = null;
                _customTag = null;
                _acdsBytes = null;
                _thumbBytes = null;
                _record = null;
                _table = null;
                _holder = null;
                _block = null;
            }

            private void FlushCustomTag()
            {
                if (_customTag != null)
                {
                    _drawing.CustomProperties.Add(new KeyValuePair<string, string>(_customTag, string.Empty));
                    _customTag = null;
                }
            }

            private void AddHeader(int code, string value)
            {
                if (code == 9)
                {
                    string name = value.Trim().TrimStart('$');

                    if (_customTag != null && name != "CUSTOMPROPERTY")
                    {
                        FlushCustomTag();
                    }

                    _headerVar = name;
                    _headerGroups = new List<KeyValuePair<int, string>>();

                    if (!_drawing._header.ContainsKey(name))
                    {
                        _drawing._header[name] = _headerGroups;
                        _drawing.HeaderNames.Add(name);
                    }
                }
                else if (_headerGroups != null)
                {
                    _headerGroups.Add(new KeyValuePair<int, string>(code, value));

                    // A custom property: its name, then its value in the variable after it; a name with no value has an empty one.
                    if (code == 1 && _headerVar == "CUSTOMPROPERTYTAG")
                    {
                        _customTag = value;
                    }
                    else if (code == 1 && _headerVar == "CUSTOMPROPERTY")
                    {
                        _drawing.CustomProperties.Add(
                            new KeyValuePair<string, string>(_customTag ?? string.Empty, value)
                        );
                        _customTag = null;
                    }
                }
            }

            private void AddAcisData(int code, string value)
            {
                if (code == 0)
                {
                    FlushAcisRecord();

                    if (value.Trim() == "ACDSRECORD")
                    {
                        _inAcdsRecord = true;
                        _acdsHandle = 0;
                        _acdsSize = -1;
                        _acdsProp = null;
                        _acdsBytes = new List<byte>();
                    }

                    return;
                }

                if (!_inAcdsRecord)
                {
                    return;
                }

                switch (code)
                {
                    case 2:
                        _acdsProp = value.Trim();
                        break;
                    case 320:
                        if (_acdsProp == null || _acdsProp == "AcDbDs::ID")
                        {
                            _acdsHandle = DwgRecord.Hex(value);
                        }

                        break;
                    case 94:
                        if (_acdsProp == null || _acdsProp == "ASM_Data")
                        {
                            _acdsSize = DwgRecord.Int(value);
                        }

                        break;
                    case 310:
                        if ((_acdsProp == null || _acdsProp == "ASM_Data") && _acdsSize >= 0)
                        {
                            _acdsBytes.AddRange(DwgObjectWriter.Unhex(value));
                        }

                        break;
                }
            }

            private void FlushAcisRecord()
            {
                if (!_inAcdsRecord)
                {
                    return;
                }

                _inAcdsRecord = false;

                if (_acdsHandle != 0 && _acdsSize > 0 && _acdsBytes.Count >= _acdsSize && _acdsHandles.Add(_acdsHandle))
                {
                    _drawing.AcisData.Add(
                        new KeyValuePair<ulong, byte[]>(_acdsHandle, _acdsBytes.GetRange(0, _acdsSize).ToArray())
                    );
                }

                _acdsBytes = null;
            }

            private void AddThumbnail(int code, string value)
            {
                if (code == 90 && _thumbSize < 0)
                {
                    _thumbSize = DwgRecord.Int(value);
                }
                else if (code == 310)
                {
                    _thumbBytes.AddRange(DwgObjectWriter.Unhex(value));
                }
            }

            private void AddRecordGroup(int code, string value)
            {
                if (code == 0)
                {
                    FlushRecord();
                    _record = new DwgRecord { Type = value.Trim() };
                }
                else
                {
                    _record?.Groups.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            private void FlushRecord()
            {
                DwgRecord record = _record;

                if (record == null)
                {
                    return;
                }

                _record = null;
                record.Split();

                if (record.Handle != 0)
                {
                    _drawing.All.Add(record);

                    if (!_drawing.ByHandle.ContainsKey(record.Handle))
                    {
                        _drawing.ByHandle[record.Handle] = record;
                    }
                }
                else if (record.Type != "CLASS" && record.Type != "ENDTAB")
                {
                    _drawing.WithoutHandle.TryGetValue(record.Type, out int count);
                    _drawing.WithoutHandle[record.Type] = count + 1;
                }

                switch (_section)
                {
                    case "CLASSES":
                        _drawing.Classes.Add(record);
                        break;
                    case "TABLES":
                        AddTableRecord(record);
                        break;
                    case "BLOCKS":
                        if (NestRecord(record))
                        {
                            AddBlockRecord(record);
                        }

                        break;
                    case "ENTITIES":
                        if (NestRecord(record))
                        {
                            _drawing.Entities.Add(record);
                        }

                        break;
                    case "OBJECTS":
                        _drawing.Objects.Add(record);
                        break;
                }
            }

            private bool NestRecord(DwgRecord record)
            {
                if (_holder != null && (record.Type == "VERTEX" || record.Type == "ATTRIB"))
                {
                    _holder.Owned.Add(record);
                    record.Container = _holder.Handle;
                    return false;
                }

                if (_holder != null && record.Type == "SEQEND")
                {
                    _holder.SeqEnd = record;
                    record.Container = _holder.Handle;
                    _holder = null;
                    return false;
                }

                _holder = null;

                if (record.Type == "POLYLINE" || (record.Type == "INSERT" && record.Of(null).Int(66) == 1))
                {
                    _holder = record;
                    record.Owned = new List<DwgRecord>();
                }

                return true;
            }

            private void AddTableRecord(DwgRecord record)
            {
                if (record.Type == "TABLE")
                {
                    _table = record;
                    _table.Records = new List<DwgRecord>();
                    _drawing.Tables.Add(_table);

                    // The head of a TABLE is its name and its handle before the subclass marker.
                    foreach (KeyValuePair<int, string> group in record.Groups)
                    {
                        if (group.Key == 2)
                        {
                            record.Type = "TABLE:" + group.Value.Trim();
                            break;
                        }
                    }
                }
                else if (record.Type == "ENDTAB")
                {
                    _table = null;
                }
                else if (_table != null)
                {
                    _table.Records.Add(record);
                    string name = record.Of(null).Text(2).Trim();

                    if (!_drawing._names.TryGetValue(record.Type, out Dictionary<string, ulong> names))
                    {
                        names = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
                        _drawing._names[record.Type] = names;
                    }

                    if (!names.ContainsKey(name))
                    {
                        names[name] = record.Handle;
                    }
                }
            }

            private void AddBlockRecord(DwgRecord record)
            {
                if (record.Type == "BLOCK")
                {
                    _block = record;
                    _block.Entities = new List<DwgRecord>();
                    _drawing.Blocks.Add(_block);
                }
                else if (_block != null)
                {
                    _block.Entities.Add(record);

                    if (record.Type == "ENDBLK")
                    {
                        _block = null;
                    }
                }
            }
        }

        private void Own(ulong owner, DwgRecord entity)
        {
            if (!Owned.TryGetValue(owner, out List<DwgRecord> list))
            {
                list = new List<DwgRecord>();
                Owned[owner] = list;
            }

            entity.Container = owner;
            list.Add(entity);
        }

        /// <summary>The groups of the header variable <paramref name="name"/> (no dollar sign); null where the file has none.</summary>
        public List<KeyValuePair<int, string>> Header(string name) =>
            _header.TryGetValue(name, out List<KeyValuePair<int, string>> groups) ? groups : null;

        /// <summary>Gives the header the variable <paramref name="name"/> where it has none.</summary>
        public void SayWhereSilent(string name, int code, int value)
        {
            if (!_header.ContainsKey(name))
            {
                _header[name] = new List<KeyValuePair<int, string>>
                {
                    new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture)),
                };
                HeaderNames.Add(name);
            }
        }

        /// <summary>
        /// Gives the header of a drawing written in a later version the variables the earlier one keeps elsewhere (a
        /// DICTIONARYVAR, or an XRECORD of <c>ACAD_2007HEADERVARS_RT</c>), as AutoCAD reads them there: a drawing of R2000
        /// saved as R2018 has no converter in between.
        /// </summary>
        internal void BringKeptVariables(string written)
        {
            int source = DxfVersions.Number(Version);
            int target = DxfVersions.Number(written);

            if (source < 1015 || source >= target)
            {
                return;
            }

            DwgRecord root = DwgFileWriter.Root(this);

            if (root == null)
            {
                return;
            }

            DwgRecord variables = Find(DwgFileWriter.EntryOf(root, "AcDbVariableDictionary"));
            DwgRecord roundTrip = target >= 1021 ? Find(DwgFileWriter.EntryOf(root, "ACAD_2007HEADERVARS_RT")) : null;

            foreach (DxfVersionConverter.KeptVariable variable in DxfVersionConverter.Kept)
            {
                int since = DxfVersions.SinceOfVariable("$" + variable.Name);

                if (since <= source || since > target || _header.ContainsKey(variable.Name))
                {
                    continue;
                }

                DwgRecord holder = variable.XrecordCode == 0 ? variables : roundTrip;
                DwgRecord kept = holder == null ? null : Find(DwgFileWriter.EntryOf(holder, variable.Entry));
                string value = kept == null ? null : KeptValue(variable, kept);

                if (value == null)
                {
                    continue;
                }

                _header[variable.Name] = new List<KeyValuePair<int, string>>
                {
                    new KeyValuePair<int, string>(variable.Code, value),
                };
                HeaderNames.Add(variable.Name);
            }
        }

        private string KeptValue(DxfVersionConverter.KeptVariable variable, DwgRecord record)
        {
            int code = variable.XrecordCode == 0 ? 1 : variable.XrecordCode;
            bool data = variable.XrecordCode == 0;

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                // The cloning flag (280) of an XRECORD stands before its data.
                if (!data)
                {
                    data = group.Key == 280;
                    continue;
                }

                if (group.Key != code)
                {
                    continue;
                }

                string value = group.Value.Trim();

                if (variable.Code == 6)
                {
                    DwgRecord linetype = Find(DwgRecord.Hex(value));
                    return linetype?.Body.FirstOrDefault(g => g.Key == 2).Value;
                }

                return code == 1004
                    ? DxfVersionConverter.ColorIndex(value)?.ToString(CultureInfo.InvariantCulture)
                    : value;
            }

            return null;
        }

        /// <summary>The first value of the header variable <paramref name="name"/>; <paramref name="otherwise"/> where the file has none.</summary>
        public string HeaderText(string name, string otherwise)
        {
            List<KeyValuePair<int, string>> groups = Header(name);
            return groups == null || groups.Count == 0 ? otherwise : groups[0].Value;
        }

        /// <summary>
        /// The code page the DWG of this drawing names, as its header does (<c>ANSI_1252</c>); ANSI_1252 where the header names
        /// none or one the file has no number for.
        /// </summary>
        public string CodePage
        {
            get
            {
                string named = HeaderText("DWGCODEPAGE", "ANSI_1252").Trim().ToUpperInvariant();
                return DwgFileWriter.CodePageNumber(named) == 30 ? "ANSI_1252" : named;
            }
        }

        /// <summary>
        /// A text as a DWG of AutoCAD 2004 or before holds it: in the bytes of the drawing's code page, a letter beyond it as
        /// its escape (<c>\U+1EDB</c> for "ớ" under ANSI_1252, which holds "é" as the byte 0xE9), as AutoCAD writes it.
        /// </summary>
        public byte[] PageBytes(string text)
        {
            text = text ?? string.Empty;
            bool ascii = true;

            foreach (char c in text)
            {
                ascii &= c < 0x80;
            }

            return ascii
                ? System.Text.Encoding.ASCII.GetBytes(text)
                : DxfReader.TextDecoding.OfPage(CodePage).Encode(text);
        }

        /// <summary>The handle of the record of the table <paramref name="table"/> (such as <c>LAYER</c>) named <paramref name="name"/>, in any case; 0 where there is none.</summary>
        public ulong HandleOf(string table, string name)
        {
            if (name == null || !_names.TryGetValue(table, out Dictionary<string, ulong> names))
            {
                return 0;
            }

            return names.TryGetValue(name.Trim(), out ulong handle) ? handle : 0;
        }

        /// <summary>The TABLE record of the table <paramref name="name"/> (such as <c>LAYER</c>); null where there is none.</summary>
        public DwgRecord Table(string name) => Tables.Find(table => table.Type == "TABLE:" + name);

        /// <summary>The record of <paramref name="handle"/>; null where there is none.</summary>
        public DwgRecord Find(ulong handle) =>
            handle != 0 && ByHandle.TryGetValue(handle, out DwgRecord record) ? record : null;

        /// <summary>Adds a record with a handle to <see cref="All"/> and <see cref="ByHandle"/>.</summary>
        public void RegisterRecord(DwgRecord record)
        {
            All.Add(record);

            if (!ByHandle.ContainsKey(record.Handle))
            {
                ByHandle[record.Handle] = record;
            }
        }

        /// <summary>
        /// Whether <paramref name="record"/> belongs to model space or a paper space, its owners followed up to the block
        /// record. The constraints and associations of a drawing are there, and AutoCAD 2021 keeps them in every version;
        /// those of a dynamic block's definition need what R2007 and later alone hold.
        /// </summary>
        public bool IsOfALayout(DwgRecord record)
        {
            for (int up = 0; up < 8 && record != null; up++)
            {
                if (record.Type == "BLOCK_RECORD")
                {
                    string name = (record.Body.Find(g => g.Key == 2).Value ?? string.Empty).Trim();
                    return name.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase);
                }

                record = Find(record.Owner);
            }

            return false;
        }

        // Gives a kept network back its name in the dictionary of a layout that owns it, which the DXF left out with it. Not where
        // a network made since has the name: the kept one, which nothing names then, is left out.
        private void Name(DwgRecord record, DwgRawObject raw)
        {
            DwgRecord dictionary = raw.Entry == null ? null : Find(raw.Owner);

            if (
                dictionary == null
                || dictionary.Type != "DICTIONARY"
                || !IsOfALayout(record)
                || dictionary.Body.Exists(g => g.Key == 3 && g.Value.Trim() == raw.Entry)
            )
            {
                return;
            }

            dictionary.Body.Add(new KeyValuePair<int, string>(3, raw.Entry));
            dictionary.Body.Add(
                new KeyValuePair<int, string>(350, raw.Handle.ToString("X", CultureInfo.InvariantCulture))
            );
        }

        /// <summary>
        /// Merges each network a DWG read kept without reading it with the one made since under its name in the same
        /// dictionary: one network under the handle of the kept one, which its actions point at from their bytes, listing
        /// them and then the new ones, numbered on from its last index. <paramref name="version"/> is the DWG written; a kept
        /// network it cannot hold is not merged. Call before <see cref="AddRawObjects"/>.
        /// </summary>
        public void MergeKeptNetworks(List<DwgRawObject> objects, int version)
        {
            foreach (DwgRawObject raw in objects ?? new List<DwgRawObject>())
            {
                if (raw.Actions == null || raw.Entry == null || !raw.IsWrittenIn(version))
                {
                    continue;
                }

                DwgRecord dictionary = Find(raw.Owner);
                int entry =
                    dictionary == null || dictionary.Type != "DICTIONARY"
                        ? -1
                        : dictionary.Body.FindIndex(g => g.Key == 3 && g.Value.Trim() == raw.Entry);

                if (entry < 0 || entry + 1 >= dictionary.Body.Count || ByHandle.ContainsKey(raw.Handle))
                {
                    continue;
                }

                DwgRecord made = Find(HandleIn(dictionary.Body[entry + 1].Value));

                if (made != null && made.Type == "ACDBASSOCNETWORK" && made.Raw == null)
                {
                    Merge(made, raw, objects);
                }
            }
        }

        private static ulong HandleIn(string value) =>
            ulong.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong handle)
                ? handle
                : 0;

        private void Merge(DwgRecord made, DwgRawObject kept, List<DwgRawObject> objects)
        {
            int at = made.Body.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbAssocNetwork");

            if (at < 0 || at + 3 >= made.Body.Count)
            {
                return;
            }

            // The new actions are numbered on from the last index of the kept network.
            foreach (DwgRecord action in All)
            {
                if (action.Owner == made.Handle)
                {
                    int head = action.Body.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbAssocAction");

                    // Its version, status, network, body and index.
                    if (head >= 0 && head + 5 < action.Body.Count && action.Body[head + 5].Key == 90)
                    {
                        action.Body[head + 5] = Number(WholeIn(action.Body[head + 5].Value) + kept.LastIndex);
                    }
                }
            }

            int last = WholeIn(made.Body[at + 2].Value) + kept.LastIndex;
            int count = WholeIn(made.Body[at + 3].Value);
            var there = new HashSet<ulong>(objects.Select(o => o.Handle));
            List<KeyValuePair<int, string>> actions = kept
                .Actions.Where(a => there.Contains(a.Value) || ByHandle.ContainsKey(a.Value))
                .Select(a => new KeyValuePair<int, string>(a.Key, a.Value.ToString("X", CultureInfo.InvariantCulture)))
                .ToList();
            made.Body[at + 2] = Number(last);
            made.Body[at + 3] = Number(count + actions.Count);
            made.Body.InsertRange(at + 4, actions);
            Renumber(made, kept.Handle);

            foreach (DwgRecord network in All)
            {
                if (network.Type == "ACDBASSOCNETWORK")
                {
                    ListOnce(network);
                }
            }

            KeyValuePair<int, string> Number(int value) =>
                new KeyValuePair<int, string>(90, value.ToString(CultureInfo.InvariantCulture));
        }

        private static int WholeIn(string value) =>
            int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0;

        // A network that listed the kept one already, and was given the new one too, lists it once.
        private static void ListOnce(DwgRecord network)
        {
            int at = network.Body.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbAssocNetwork");

            if (at < 0 || at + 3 >= network.Body.Count)
            {
                return;
            }

            int count = WholeIn(network.Body[at + 3].Value);
            var listed = new HashSet<ulong>();

            for (int i = at + 4; i < at + 4 + count && i < network.Body.Count; )
            {
                if (listed.Add(HandleIn(network.Body[i].Value)))
                {
                    i++;
                    continue;
                }

                network.Body.RemoveAt(i);
                count--;
            }

            network.Body[at + 3] = new KeyValuePair<int, string>(90, count.ToString(CultureInfo.InvariantCulture));
        }

        // Gives a record another handle, and every pointer to it with it.
        private void Renumber(DwgRecord record, ulong handle)
        {
            ulong was = record.Handle;
            string written = handle.ToString("X", CultureInfo.InvariantCulture);
            ByHandle.Remove(was);
            record.Handle = handle;
            ByHandle[handle] = record;

            foreach (DwgRecord other in All)
            {
                if (other.Owner == was)
                {
                    other.Owner = handle;
                }

                if (other.XDictionary == was)
                {
                    other.XDictionary = handle;
                }

                for (int i = 0; i < other.Reactors.Count; i++)
                {
                    if (other.Reactors[i] == was)
                    {
                        other.Reactors[i] = handle;
                    }
                }

                for (int i = 0; i < other.Body.Count; i++)
                {
                    int code = other.Body[i].Key;

                    if (code >= 330 && code <= 369 && HandleIn(other.Body[i].Value) == was)
                    {
                        other.Body[i] = new KeyValuePair<int, string>(code, written);
                    }
                }
            }
        }

        /// <summary>
        /// Adds to the objects those a DWG read kept without reading them, each under its handle; one whose handle a record of
        /// the drawing has is not added.
        /// </summary>
        public void AddRawObjects(List<DwgRawObject> objects)
        {
            if (objects == null)
            {
                return;
            }

            foreach (DwgRawObject raw in objects)
            {
                // An entity whose block was erased went with it.
                if (ByHandle.ContainsKey(raw.Handle) || (raw.Entity != null && Find(raw.Owner)?.Type != "BLOCK_RECORD"))
                {
                    continue;
                }

                var record = new DwgRecord
                {
                    Type = raw.Name,
                    Handle = raw.Handle,
                    Owner = raw.Owner,
                    XDictionary = raw.XDictionary,
                    Raw = raw,
                };

                if (raw.Reactors != null)
                {
                    record.Reactors.AddRange(raw.Reactors);
                }

                Name(record, raw);

                Objects.Add(record);
                RegisterRecord(record);

                if (raw.Entity != null)
                {
                    record.Container = raw.Owner;

                    if (raw.Entity.Sab != null)
                    {
                        AcisData.Add(new KeyValuePair<ulong, byte[]>(raw.Handle, raw.Entity.Sab));
                    }
                }
            }

            PlaceRawEntities(objects);
        }

        // Puts each kept entity among those of its block where it stood: after the last entity before it, in the order the
        // block was read in, that the block still has, so that entities erased or added since move none of them. Those of
        // one block are placed together, in one pass over its list.
        private void PlaceRawEntities(List<DwgRawObject> objects)
        {
            var blocks = new Dictionary<ulong, List<DwgRawObject>>();
            var owners = new List<ulong>();

            foreach (DwgRawObject raw in objects)
            {
                if (raw.Entity == null || Find(raw.Handle)?.Raw != raw)
                {
                    continue;
                }

                if (!blocks.TryGetValue(raw.Owner, out List<DwgRawObject> list))
                {
                    list = new List<DwgRawObject>();
                    blocks.Add(raw.Owner, list);
                    owners.Add(raw.Owner);
                }

                list.Add(raw);
            }

            foreach (ulong owner in owners)
            {
                if (!Owned.TryGetValue(owner, out List<DwgRecord> entities))
                {
                    entities = new List<DwgRecord>();
                    Owned[owner] = entities;
                }

                var present = new HashSet<ulong>();

                foreach (DwgRecord entity in entities)
                {
                    present.Add(entity.Handle);
                }

                var here = new Dictionary<ulong, DwgRawObject>();

                foreach (DwgRawObject raw in blocks[owner])
                {
                    here[raw.Handle] = raw;
                }

                // The kept entities that follow each entity of the list, 0 for those that stand first.
                var after = new Dictionary<ulong, List<DwgRecord>>();
                ulong anchor = 0;

                foreach (ulong handle in blocks[owner][0].Entity.Order)
                {
                    if (here.ContainsKey(handle))
                    {
                        if (!after.TryGetValue(anchor, out List<DwgRecord> follow))
                        {
                            follow = new List<DwgRecord>();
                            after.Add(anchor, follow);
                        }

                        follow.Add(Find(handle));
                        here.Remove(handle);
                    }
                    else if (present.Contains(handle))
                    {
                        anchor = handle;
                    }
                }

                var merged = new List<DwgRecord>(entities.Count + blocks[owner].Count);

                if (after.TryGetValue(0, out List<DwgRecord> first))
                {
                    merged.AddRange(first);
                }

                foreach (DwgRecord entity in entities)
                {
                    merged.Add(entity);

                    if (after.TryGetValue(entity.Handle, out List<DwgRecord> follow))
                    {
                        merged.AddRange(follow);
                    }
                }

                // One the order does not name stands last.
                foreach (DwgRawObject raw in blocks[owner])
                {
                    if (here.ContainsKey(raw.Handle))
                    {
                        merged.Add(Find(raw.Handle));
                    }
                }

                Owned[owner] = merged;
            }
        }

        /// <summary>Records the handle of a table record under its table and name (first wins, case-insensitive).</summary>
        public void RegisterName(string table, string name, ulong handle)
        {
            if (!_names.TryGetValue(table, out Dictionary<string, ulong> names))
            {
                names = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
                _names[table] = names;
            }

            string key = (name ?? string.Empty).Trim();

            if (!names.TryGetValue(key, out ulong existing) || existing == 0)
            {
                names[key] = handle;
            }
        }

        /// <summary>Reduces the count of handleless records of <paramref name="type"/> when one is given a handle.</summary>
        public void DecrementWithoutHandle(string type)
        {
            if (WithoutHandle.TryGetValue(type, out int count))
            {
                if (count <= 1)
                {
                    WithoutHandle.Remove(type);
                }
                else
                {
                    WithoutHandle[type] = count - 1;
                }
            }
        }

        /// <summary>
        /// Assigns handles to <paramref name="block"/>, its <c>ENDBLK</c> and its entities where missing, sets their
        /// owner to <paramref name="blockRecord"/>, registers <see cref="BlockEnds"/>, and owns the block's entities
        /// under <paramref name="blockRecord"/> so the subsequent orphan pass leaves them out of model space.
        /// </summary>
        public void AttachBlockToRecord(DwgRecord block, ulong blockRecord, Func<ulong> nextHandle)
        {
            ulong previousOwner = block.Owner;

            if (block.Handle == 0)
            {
                block.Handle = nextHandle();
                RegisterRecord(block);
                DecrementWithoutHandle(block.Type);
            }

            block.Owner = blockRecord;

            DwgRecord end =
                block.Entities != null
                && block.Entities.Count > 0
                && block.Entities[block.Entities.Count - 1].Type == "ENDBLK"
                    ? block.Entities[block.Entities.Count - 1]
                    : null;

            if (end != null)
            {
                if (end.Handle == 0)
                {
                    end.Handle = nextHandle();
                    RegisterRecord(end);
                    DecrementWithoutHandle(end.Type);
                }

                end.Owner = blockRecord;
            }

            if (
                previousOwner != blockRecord
                && BlockEnds.TryGetValue(previousOwner, out DwgRecord[] oldEnds)
                && oldEnds[0] == block
            )
            {
                BlockEnds.Remove(previousOwner);
            }

            BlockEnds[blockRecord] = new[] { block, end };

            if (block.Entities == null)
            {
                return;
            }

            foreach (DwgRecord entity in block.Entities)
            {
                if (entity.Type == "ENDBLK")
                {
                    continue;
                }

                EnsureEntityHandles(entity, nextHandle);
                entity.Owner = blockRecord;
                Own(blockRecord, entity);
            }

            if (
                previousOwner != 0
                && previousOwner != blockRecord
                && Owned.TryGetValue(previousOwner, out List<DwgRecord> oldOwned)
            )
            {
                oldOwned.RemoveAll(entity => entity.Container != previousOwner);
            }
        }

        /// <summary>
        /// Assigns handles to ownerless ENTITIES records that lack one (and any nested vertices, attributes and
        /// SEQENDs) and attaches every ownerless ENTITIES record to model or paper space. A record naming an owner the drawing
        /// lacks is ownerless: the block record a drawing with no TABLES section names.
        /// </summary>
        public void EnsureEntityHandlesAndOwners(ulong modelSpace, ulong paperSpace, Func<ulong> nextHandle)
        {
            var lacking = new List<ulong>();

            foreach (ulong owner in Owned.Keys)
            {
                if (owner != 0 && Find(owner) == null)
                {
                    lacking.Add(owner);
                }
            }

            lacking.Sort();
            lacking.Insert(0, 0);
            var orphans = new List<DwgRecord>();

            foreach (ulong owner in lacking)
            {
                if (Owned.TryGetValue(owner, out List<DwgRecord> list))
                {
                    orphans.AddRange(list);
                    Owned.Remove(owner);
                }
            }

            foreach (DwgRecord entity in orphans)
            {
                EnsureEntityHandles(entity, nextHandle);
                ulong space = (entity.Paper || entity.Of("AcDbEntity").Int(67) == 1) ? paperSpace : modelSpace;
                entity.Owner = space;
                Own(space, entity);
            }
        }

        private void EnsureEntityHandles(DwgRecord entity, Func<ulong> nextHandle)
        {
            if (entity.Handle == 0)
            {
                entity.Handle = nextHandle();
                RegisterRecord(entity);
                DecrementWithoutHandle(entity.Type);
            }

            if (entity.Owned != null)
            {
                foreach (DwgRecord sub in entity.Owned)
                {
                    if (sub.Handle == 0)
                    {
                        sub.Handle = nextHandle();
                        RegisterRecord(sub);
                        DecrementWithoutHandle(sub.Type);
                    }

                    if (sub.Owner == 0)
                    {
                        sub.Owner = entity.Handle;
                    }

                    if (sub.Container == 0)
                    {
                        sub.Container = entity.Handle;
                    }
                }
            }

            if (entity.SeqEnd != null)
            {
                if (entity.SeqEnd.Handle == 0)
                {
                    entity.SeqEnd.Handle = nextHandle();
                    RegisterRecord(entity.SeqEnd);
                    DecrementWithoutHandle(entity.SeqEnd.Type);
                }

                if (entity.SeqEnd.Owner == 0)
                {
                    entity.SeqEnd.Owner = entity.Handle;
                }

                if (entity.SeqEnd.Container == 0)
                {
                    entity.SeqEnd.Container = entity.Handle;
                }
            }
        }
    }
}
