using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Turns the text of a DXF file into the text of the same drawing in another version, as AutoCAD 2021's <c>SaveAs</c> to
    /// that version does: the header variables, the groups of each record and the records themselves limited to what the
    /// version holds, and what a newer version added left out or given its older form.
    /// </summary>
    /// <remarks>
    /// <para>
    /// AutoCAD keeps every kind of entity and object it has when it saves an older version (a drawing with 15 multileaders,
    /// 2 tables and 2 meshes saved as R2000 has 15, 2 and 2), and trims what each writes to what the version holds; so does
    /// this: a group a subclass of the version has not is taken out (<see cref="DxfVersions"/>), a pointer to a record taken
    /// out with it, and the dictionary left empty by it.
    /// </para>
    /// <para>
    /// What the version holds in another form is given that form, as AutoCAD 2021 does: the ACIS body of a solid, binary in the
    /// data store from R2013 and text in the entity before it, is turned into the other (<c>Solids</c>, and <c>Regions</c> for a
    /// region of flat faces, which is written again); the cells of a table of plain text, written in two forms on either side of
    /// R2007, from one to the other (<c>TableDown</c>, <c>TableUp</c>; a number, a general value and a field are words and a
    /// handle in the older form); the visual styles of R2007, R2010 and R2013, each in a
    /// form of its own (<c>VisualStyle</c>, with the round trip AutoCAD keeps of what the older form has no place for); and the columns of an MTEXT, in its extended data to R2013 and in an embedded object
    /// from R2018 (<c>Columns</c>, <c>ColumnsUp</c>). What cannot be given its form is left out or replaced, and said: a table
    /// whose cells hold more than words, numbers, a general value, fields, dates and points becomes the block it is
    /// drawn with, and a body whose records the converter does not
    /// place (the splines of the ACIS 4.00 text of R2000, a solid made by a sweep) is kept as it is between the versions that hold text, and
    /// left out going to R2013 or later (AutoCAD reads a file whose entity holds text there as no drawing) and, its data being
    /// binary, going from R2013 to R2010 or before.
    /// </para>
    /// <para>
    /// R12 (AC1009) is written by rules of its own (DxfVersionConverter.R12.cs and <see cref="DxfR12Explosion"/>): what R12 lacks is
    /// first broken into what it holds, then the records are given the groups, tables and names R12 has.
    /// </para>
    /// </remarks>
    internal sealed partial class DxfVersionConverter
    {
        // The records in one place hold the 1 300 groups of AutoCAD's own drawing in some 40 MB of text: a group is a pair.
        private readonly struct Group
        {
            internal Group(int code, string value)
            {
                Code = code;
                Value = value;
            }

            internal int Code { get; }

            internal string Value { get; }
        }

        private sealed class Record
        {
            internal Record()
            {
                Groups = new List<Group>(16);
            }

            internal List<Group> Groups { get; set; }

            internal bool Dropped { get; set; }

            internal bool Lost { get; set; }

            /// <summary>Whether the ACIS data of the record was written anew for the target version (a region of flat faces).</summary>
            internal bool Rebuilt { get; set; }

            internal string Type => Groups[0].Value;
        }

        private sealed class Section
        {
            internal Section(string name)
            {
                Name = name;
                Records = new List<Record>();
            }

            internal string Name { get; }

            internal List<Record> Records { get; }
        }

        private readonly int _target;
        private readonly List<Group> _prefix = new List<Group>();
        private readonly List<Section> _sections = new List<Section>();
        private readonly HashSet<string> _dropped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, int> _left = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );
        private readonly SortedDictionary<string, int> _replaced = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );

        // What goes with what was left out or replaced, which is not told: what an owner owns.
        private readonly SortedDictionary<string, int> _quiet = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );
        private readonly List<string> _owning = new List<string>();
        private string _lineEnd = "\r\n";
        private bool _padded = true;
        private int _source;

        // Whether an MTEXT of the text written for R2018 or later has a frame.
        private bool _framed;

        // The entities by their handles, indexed where a border polyline is first looked for.
        private Dictionary<string, Record> _borderLines;

        // The short values of the text read, each kept once however often it stands (a file holds "0", "1" and "AcDbEntity" by
        // the hundred thousand), found by a hash of its letters; and the line of each code as the file is written.
        private readonly string[] _interned = new string[8192];
        private string[] _codeLines;
        private int _length;

        // Whether the text is made for a DWG, which holds what the DXF of a version leaves out where the version's object has a place
        // for it (the colours of a detail or section view style, which a DWG of R2000 holds as indexes and its DXF not at all).
        private readonly bool _forDwg;

        // Converted for a copy into an older drawing: the material of an entity stays with it, as a copy that converts nothing
        // keeps it.
        private bool _keepMaterials;

        private DxfVersionConverter(int target, bool forDwg)
        {
            _target = target;
            _forDwg = forDwg;
        }

        /// <summary>
        /// Gives the text of a DXF file in another version.
        /// </summary>
        /// <param name="text">The text of the file, of R2000 to R2018.</param>
        /// <param name="target">The version, as 1015 for AC1015.</param>
        /// <param name="said">Where what was left out or replaced is told, a sentence each; null for nowhere.</param>
        /// <param name="fontSearchPath">The folders of the fonts an MTEXT broken into texts for R12 is laid out in, as <see cref="DxfDatabase.FontSearchPath"/>; null for none.</param>
        /// <param name="forDwg">Whether the text is made to be written as a DWG, which keeps what the DXF of the version leaves out where the DWG has a place for it.</param>
        /// <param name="left">Where what was left out is counted by its type, added to what it holds; null for nowhere.</param>
        /// <returns>The text, in the line ends and the padding of the codes of the text given.</returns>
        /// <exception cref="NotSupportedException">Thrown when the file is older than R2000, or names no version.</exception>
        /// <exception cref="FormatException">Thrown when the text is not groups of a code and a value.</exception>
        internal static string Convert(
            string text,
            int target,
            IList<string> said,
            string fontSearchPath = null,
            bool forDwg = false,
            IDictionary<string, int> left = null
        )
        {
            DxfVersionConverter converter = Prepare(text, target, said, fontSearchPath, forDwg);
            converter.CountLeft(left);
            return converter.Write();
        }

        /// <summary>
        /// Gives a DXF file in another version as the bytes <see cref="DxfFile.Parse(string)"/> would keep of the text
        /// <see cref="Convert"/> gives, without that text: UTF-8, written straight from the groups, where the text is all ASCII
        /// or the version is R2007 or later, which is every text but one with letters beyond ASCII for a version before R2007,
        /// whose letters the code page of its header encodes (<see cref="DxfReader.TextDecoding.OfText"/>).
        /// </summary>
        /// <param name="text">The text of the file, of R2000 to R2018.</param>
        /// <param name="target">The version, as 1015 for AC1015.</param>
        /// <param name="said">Where what was left out or replaced is told, a sentence each; null for nowhere.</param>
        /// <param name="fontSearchPath">The folders of the fonts an MTEXT broken into texts for R12 is laid out in; null for none.</param>
        /// <param name="length">How many bytes of the array given are the file's.</param>
        /// <param name="kept">The text where the bytes are not what is kept of it, as <see cref="Convert"/> gives it; null otherwise.</param>
        /// <param name="whole">Whether the bytes are the file as it is saved: opening them as a file would change none, as it would one with
        /// a face of a polyface mesh whose marker AcDbVertex stands before its AcDbFaceRecord, and as it would refuse one with no
        /// ENTITIES section; false for R12, whose text is broken and read again first.</param>
        /// <param name="keepMaterials">Whether an entity keeps its material, as in a copy that converts nothing.</param>
        /// <returns>The bytes, in an array that may be longer than the file; null where the text is given in <paramref name="kept"/>.</returns>
        /// <exception cref="NotSupportedException">Thrown when the file is older than R2000, or names no version.</exception>
        /// <exception cref="FormatException">Thrown when the text is not groups of a code and a value.</exception>
        internal static byte[] ConvertToBytes(
            string text,
            int target,
            IList<string> said,
            string fontSearchPath,
            out int length,
            out string kept,
            out bool whole,
            bool keepMaterials = false
        ) =>
            Prepare(text, target, said, fontSearchPath, false, keepMaterials)
                .WriteBytes(out length, out kept, out whole);

        /// <summary>
        /// Converts a <see cref="DxfFile"/> to <paramref name="target"/> for the DWG writer and feeds each resulting
        /// (code, value) pair directly to <paramref name="take"/>, without building a whole-file DXF string on input or output.
        /// </summary>
        internal static void ConvertGroups(
            DxfFile file,
            int target,
            IList<string> said,
            ProgressSteps progress,
            Action<int, string> take,
            IDictionary<string, int> left = null
        )
        {
            var converter = new DxfVersionConverter(target, true);
            converter._measure = () => file.Database;
            converter.Read(file, progress);
            converter.Run();

            if (said != null)
            {
                converter.Say(said);
            }

            converter.CountLeft(left);
            converter.WriteGroups(take, progress);
        }

        /// <summary>The converter after it has read the text and given it the form of the version, ready to be written.</summary>
        private static DxfVersionConverter Prepare(
            string text,
            int target,
            IList<string> said,
            string fontSearchPath,
            bool forDwg,
            bool keepMaterials = false
        )
        {
            var converter = new DxfVersionConverter(target, forDwg) { _keepMaterials = keepMaterials };

            if (!string.IsNullOrWhiteSpace(fontSearchPath))
            {
                string read = text;
                DxfDatabase measuring = null;
                converter._measure = () =>
                    measuring
                    ?? (
                        measuring = new Func<DxfDatabase>(() =>
                        {
                            DxfDatabase database = DxfDatabase.ParseState(read);
                            database.FontSearchPath = fontSearchPath;
                            return database;
                        })()
                    );
            }

            if (target == DxfVersions.R12)
            {
                text = converter.R12Break(text, fontSearchPath);
            }

            converter.Read(text);
            converter.Run();

            if (said != null)
            {
                converter.Say(said);
            }

            return converter;
        }

        #region Reading and writing

        /// <summary>Reads the groups of the text into sections of records: those of the header by their group 9, the others by their 0.</summary>
        private void Read(string text)
        {
            _length = text.Length;
            int at = 0;
            int lineNumber = 0;
            bool first = true;
            var state = new ReaderState(this);

            while (at < text.Length)
            {
                int codeStart = at;
                int codeEnd = EndOfLine(text, ref at);
                string value = NextValue(text, ref at);
                lineNumber += 2;

                if (first)
                {
                    first = false;
                    _lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                    _padded = codeEnd > codeStart && text[codeStart] == ' ';
                }

                if (value == null || !TryCode(text, codeStart, codeEnd, out int code))
                {
                    throw new FormatException(
                        "Line " + (lineNumber - 1).ToString(CultureInfo.InvariantCulture) + " is not a group code."
                    );
                }

                if (!state.Take(code, value))
                {
                    break;
                }
            }

            if (state.ExpectSectionName)
            {
                throw new FormatException("A section has no name.");
            }
        }

        /// <summary>Reads the groups of a <see cref="DxfFile"/> into sections of records without building a whole-file text string.</summary>
        private void Read(DxfFile file, ProgressSteps progress)
        {
            var state = new ReaderState(this);
            int count = 0;
            progress?.Stage(0.0, 0.25);

            file.ReadGroups(
                (code, value, read, total) =>
                {
                    if ((count++ & 4095) == 0)
                    {
                        progress?.Report(read, total);
                    }

                    return state.Take(code, value);
                },
                out bool firstLinePadded
            );

            _padded = firstLinePadded;

            if (state.ExpectSectionName)
            {
                throw new FormatException("A section has no name.");
            }
        }

        /// <summary>Shared grouping state machine fed by both <see cref="Read(string)"/> and <see cref="Read(DxfFile, ProgressSteps)"/>.</summary>
        private sealed class ReaderState
        {
            private readonly DxfVersionConverter _owner;
            private Section _section;
            private Record _record;
            private bool _header;

            internal ReaderState(DxfVersionConverter owner) => _owner = owner;

            internal bool ExpectSectionName { get; private set; }

            internal bool Take(int code, string value)
            {
                if (ExpectSectionName)
                {
                    if (code == 999)
                    {
                        return true;
                    }

                    ExpectSectionName = false;
                    _section = new Section(value);
                    _owner._sections.Add(_section);
                    _header = value == "HEADER";
                    _record = null;
                    return true;
                }

                if (code == 0 && value == "SECTION")
                {
                    ExpectSectionName = true;
                    return true;
                }

                if (code == 0 && value == "ENDSEC")
                {
                    _section = null;
                    _record = null;
                    return true;
                }

                if (code == 0 && value == "EOF")
                {
                    return false;
                }

                if (_section == null)
                {
                    if (!_owner._forDwg)
                    {
                        _owner._prefix.Add(new Group(code, value));
                    }

                    return true;
                }

                if (_record == null || (_header ? code == 9 : code == 0))
                {
                    _record = new Record();
                    _section.Records.Add(_record);
                }

                _record.Groups.Add(new Group(code, value));
                return true;
            }
        }

        /// <summary>Feeds the converted sections to <paramref name="take"/> as (code, value) pairs, as <see cref="Write"/> lays them out.</summary>
        private void WriteGroups(Action<int, string> take, ProgressSteps progress)
        {
            int totalRecords = 0;

            foreach (Section section in _sections)
            {
                totalRecords += section.Records.Count;
            }

            int done = 0;
            progress?.Stage(0.25, 0.50);

            foreach (Group group in _prefix)
            {
                take(group.Code, group.Value);
            }

            foreach (Section section in _sections)
            {
                take(0, "SECTION");
                take(2, section.Name);

                foreach (Record record in section.Records)
                {
                    if ((done++ & 4095) == 0)
                    {
                        progress?.Report(done, totalRecords);
                    }

                    if (record.Dropped)
                    {
                        continue;
                    }

                    foreach (Group group in record.Groups)
                    {
                        take(group.Code, group.Value);
                    }
                }

                take(0, "ENDSEC");
            }

            take(0, "EOF");
        }

        /// <summary>Where the line at a place ends, a carriage return before its line feed left out, and the place moved to the next line.</summary>
        private static int EndOfLine(string text, ref int at)
        {
            int end = text.IndexOf('\n', at);
            int next = end < 0 ? text.Length : end + 1;

            if (end < 0)
            {
                end = text.Length;
            }

            int stop = end > at && text[end - 1] == '\r' ? end - 1 : end;
            at = next;
            return stop;
        }

        /// <summary>The next line as a value, one read already kept as it was; null at the end of the text.</summary>
        private string NextValue(string text, ref int at)
        {
            if (at >= text.Length)
            {
                return null;
            }

            int start = at;
            int stop = EndOfLine(text, ref at);
            int length = stop - start;

            if (length == 0)
            {
                return string.Empty;
            }

            if (length > 32)
            {
                return text.Substring(start, length);
            }

            uint hash = 2166136261;

            for (int i = start; i < stop; i++)
            {
                hash = unchecked((hash ^ text[i]) * 16777619);
            }

            int slot = (int)(hash & (uint)(_interned.Length - 1));
            string held = _interned[slot];

            if (held != null && held.Length == length && string.CompareOrdinal(text, start, held, 0, length) == 0)
            {
                return held;
            }

            held = text.Substring(start, length);
            _interned[slot] = held;
            return held;
        }

        /// <summary>Reads the code of a group from the line between two places, as an integer is read from the line with its white space cut off.</summary>
        private static bool TryCode(string text, int start, int end, out int code)
        {
            code = 0;

            while (start < end && char.IsWhiteSpace(text[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(text[end - 1]))
            {
                end--;
            }

            if (start >= end)
            {
                return false;
            }

            bool negative = text[start] == '-';

            if (negative || text[start] == '+')
            {
                start++;
            }

            if (start >= end)
            {
                return false;
            }

            long value = 0;

            for (; start < end; start++)
            {
                char c = text[start];

                if (c < '0' || c > '9')
                {
                    return false;
                }

                value = value * 10 + (c - '0');

                if (value > 2147483648L)
                {
                    return false;
                }
            }

            value = negative ? -value : value;

            if (value > int.MaxValue || value < int.MinValue)
            {
                return false;
            }

            code = (int)value;
            return true;
        }

        /// <summary>The text of the sections, as AutoCAD lays a file out: each section between its SECTION and ENDSEC, the file closed by EOF.</summary>
        private string Write()
        {
            // About as long as the text read: a file of 11 million letters is not written in thousands of chunks.
            var text = new StringBuilder(Math.Max(1 << 16, _length + _length / 8));
            WriteGroups((code, value) => Append(text, code, value), null);
            return text.ToString();
        }

        // The file as bytes, written by WriteBytes: its buffer, how much of it is written, and whether a letter beyond ASCII is in it.
        private byte[] _out;
        private int _count;
        private bool _beyond;

        /// <summary>
        /// The sections as <see cref="Write"/> lays them out, written as the UTF-8 bytes of that text; where a letter beyond ASCII
        /// is in a file of a version before R2007 the bytes are not what is kept of the text (it is encoded in the code page of
        /// its header), so the text is given instead.
        /// </summary>
        private byte[] WriteBytes(out int length, out string kept, out bool whole)
        {
            // About as long as the text read: ASCII is a byte a letter, and a file is mostly ASCII.
            _out = new byte[Math.Max(1 << 16, _length + _length / 8)];
            _count = 0;
            _beyond = false;

            // What opening the bytes as a file would find: groups outside the sections, a polyface face as GeometryHelper 13.0.0
            // wrote one, and no ENTITIES section.
            bool plain = _target != DxfVersions.R12;
            bool entities = false;
            bool inSection = false;
            bool expectSection = false;
            bool inVertex = false;

            WriteGroups(
                (code, value) =>
                {
                    if (expectSection)
                    {
                        if (code != 999)
                        {
                            expectSection = false;
                            inSection = true;
                            entities |= value.Trim() == "ENTITIES";
                        }
                    }
                    else if (!inSection)
                    {
                        if (code == 0 && value == "SECTION")
                        {
                            expectSection = true;
                        }
                        else if (!(code == 0 && value == "EOF"))
                        {
                            plain &= code == 999;
                        }
                    }
                    else if (code == 0 && value == "ENDSEC")
                    {
                        inSection = false;
                        inVertex = false;
                    }
                    else if (code == 0)
                    {
                        inVertex = value.Trim() == "VERTEX";
                    }
                    else if (plain && inVertex && code == 100)
                    {
                        plain &= value.IndexOf("AcDbFaceRecord", StringComparison.Ordinal) < 0;
                    }

                    Put(code, value);
                },
                null
            );

            whole = plain && entities;

            if (_beyond && _target < 1021)
            {
                _out = null;
                length = 0;
                kept = Write();
                whole = false;
                return null;
            }

            byte[] bytes = _out;
            length = _count;
            kept = null;
            _out = null;
            return bytes;
        }

        /// <summary>Writes a group as <see cref="Append(StringBuilder, int, string)"/> does, as bytes.</summary>
        private void Put(int code, string value)
        {
            Put(CodeLine(code));
            Put(value);
            Put(_lineEnd);
        }

        private void Put(string text)
        {
            if (_out.Length - _count < text.Length)
            {
                Array.Resize(ref _out, Math.Max(_out.Length * 2, _count + text.Length));
            }

            byte[] bytes = _out;
            int at = _count;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c >= 0x80)
                {
                    bool surrogate = false;

                    for (int k = i; k < text.Length; k++)
                    {
                        if (char.IsSurrogate(text[k]))
                        {
                            surrogate = true;
                            break;
                        }
                    }

                    // A letter beyond ASCII, encoded as UTF-8, with UTF-16 surrogates escaped as \U+XXXX as AutoCAD 2021 requires.
                    byte[] letters = surrogate ? Utf8Decoding.Encode(text) : Utf8.GetBytes(text);

                    if (_out.Length - _count < letters.Length)
                    {
                        Array.Resize(ref _out, Math.Max(_out.Length * 2, _count + letters.Length));
                    }

                    Buffer.BlockCopy(letters, 0, _out, _count, letters.Length);
                    _count += letters.Length;
                    _beyond = true;
                    return;
                }

                bytes[at++] = (byte)c;
            }

            _count = at;
        }

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private static readonly DxfReader.TextDecoding Utf8Decoding = DxfReader
            .TextDecoding.OfPage("ANSI_1252")
            .WithLetters("AC1021", null);

        private void Append(StringBuilder text, int code, string value) =>
            text.Append(CodeLine(code)).Append(value).Append(_lineEnd);

        /// <summary>The line of a code as the file writes it, padded where the file pads, with its line end; kept for the codes the format has.</summary>
        private string CodeLine(int code)
        {
            bool known = code >= 0 && code < 1100;
            string line = known ? (_codeLines ?? (_codeLines = new string[1100]))[code] : null;

            if (line == null)
            {
                string number = code.ToString(CultureInfo.InvariantCulture);
                line = (_padded ? new string(' ', Math.Max(0, 3 - number.Length)) : string.Empty) + number + _lineEnd;

                if (known)
                {
                    _codeLines[code] = line;
                }
            }

            return line;
        }

        /// <summary>A whole number given to a group as AutoCAD writes it: the width of its range of codes where the file pads.</summary>
        private Group Whole(int code, int value) => Whole(code, value, _padded);

        private static Group Whole(int code, int value, bool padded)
        {
            string number = value.ToString(CultureInfo.InvariantCulture);
            int width =
                !padded ? 0
                : (code >= 90 && code <= 99) || code == 1071 ? 9
                : 6;
            return new Group(code, number.PadLeft(width));
        }

        #endregion

        #region The run

        private void Run()
        {
            if (_target == DxfVersions.R12)
            {
                RunR12();
                return;
            }

            Section header = Find("HEADER");
            _source = header == null ? -1 : VersionOf(header);

            if (_source < 1015)
            {
                throw new NotSupportedException(
                    "A drawing of R12 to R14 is saved as it is: its records are not those of R2000 and later."
                );
            }

            ConvertSummaryInfo(header);
            KeepVariablesGoingDown(header);
            ConvertHeader(header);
            BringVariablesBack(header);
            Regions();
            Solids();
            Plan();
            Own();
            RoundTripOf2007();
            MTextAttributes();

            if (_target < 1032)
            {
                SplitColumns();
            }

            // The data store of the file holds the bodies of R2013 and later, binary; no version before has it.
            if (_target < 1027)
            {
                _sections.RemoveAll(s => s.Name == "ACDSDATA");
            }

            foreach (string name in new[] { "TABLES", "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    if (!record.Dropped)
                    {
                        Reform(record);
                    }
                }
            }

            // The objects made on the way (the round trip of a style going down) join the others.
            Find("OBJECTS")?.Records.AddRange(_added);
            Clean();
            NameMaintenance(header);
            MLeadersVersion();
            Classes();
            Letters();
        }

        /// <summary>
        /// Names in the header the maintenance release of the target where it names none and the drawing holds a text frame,
        /// as AutoCAD 2021 writes it (it discards a framed DXF of R2018 naming release 0, and opens one naming none); one the
        /// header names is converted with it.
        /// </summary>
        private void NameMaintenance(Section header)
        {
            if (!_framed || header == null || header.Records.Exists(r => r.Groups[0].Value == "$ACADMAINTVER"))
            {
                return;
            }

            var release = new Record();
            release.Groups.Add(new Group(9, "$ACADMAINTVER"));
            release.Groups.Add(Whole(90, DxfVersions.Maintenance(_target)));
            header.Records.Insert(header.Records.FindIndex(r => r.Groups[0].Value == "$ACADVER") + 1, release);
        }

        private Section Find(string name)
        {
            foreach (Section section in _sections)
            {
                if (section.Name == name)
                {
                    return section;
                }
            }

            return null;
        }

        /// <summary>The number of the version a header names (<c>$ACADVER</c>); -1 where it names none.</summary>
        private static int VersionOf(Section header)
        {
            foreach (Record record in header.Records)
            {
                if (record.Groups[0].Value == "$ACADVER" && record.Groups.Count > 1)
                {
                    return DxfVersions.Number(record.Groups[1].Value);
                }
            }

            return -1;
        }

        /// <summary>The header with the variables the version has not left out and its <c>$ACADVER</c> the version's.</summary>
        private void ConvertHeader(Section header)
        {
            var kept = new List<Record>(header.Records.Count);

            foreach (Record record in header.Records)
            {
                string name = record.Groups[0].Value;

                if (name == "$ACADVER" && record.Groups.Count > 1)
                {
                    record.Groups[1] = new Group(record.Groups[1].Code, DxfVersions.Name(_target));
                }
                else if (name == "$ACADMAINTVER" && record.Groups.Count > 1)
                {
                    // The maintenance version of the drawing's format, as AutoCAD 2021 writes it for each: a 90 from R2018 on.
                    record.Groups[1] =
                        _target >= 1032
                            ? Whole(90, DxfVersions.Maintenance(_target))
                            : Whole(70, DxfVersions.Maintenance(_target));
                }
                else if (name == "$XCLIPFRAME" && record.Groups.Count > 1)
                {
                    // Whether the frame of an xref clip shows: a flag (290) before R2010, a number (280) of nought, one or two
                    // from then on, where AutoCAD writes the frame that shows and does not plot, 2, as nought before it.
                    Number(record.Groups[1].Value, out int frame);
                    record.Groups[1] = _target >= 1024 ? Whole(280, frame) : Whole(290, frame == 1 ? 1 : 0);
                }

                if (DxfVersions.SinceOfVariable(name) <= _target)
                {
                    kept.Add(record);
                }
            }

            header.Records.Clear();
            header.Records.AddRange(kept);
        }

        /// <summary>
        /// Moves drawing and custom properties across the R2000 / R2004 boundary, as AutoCAD 2021 does: from the header
        /// (<c>$TITLE..$CUSTOMPROPERTY</c>) into a <c>DWGPROPS</c> XRECORD in <c>NAMEDOBJDICT</c> when saving R2004+ as
        /// R2000, and from <c>DWGPROPS</c> into the header after <c>$DWGCODEPAGE</c> (removing <c>DWGPROPS</c>) when
        /// saving R2000 as R2004+.
        /// </summary>
        private void ConvertSummaryInfo(Section header)
        {
            if (header == null)
            {
                return;
            }

            if (_source >= 1018 && _target < 1018)
            {
                MoveHeaderSummaryToDwgProps(header);
            }
            else if (_source < 1018 && _target >= 1018)
            {
                MoveDwgPropsToHeaderSummary(header);
            }
        }

        private void MoveHeaderSummaryToDwgProps(Section header)
        {
            var texts = new string[7];
            var customPairs = new List<KeyValuePair<string, string>>();
            string hyperlinkBase = string.Empty;
            string editing = null;
            string created = null;
            string updated = null;
            bool hasHeaderSummary = false;

            foreach (Record record in header.Records)
            {
                if (record.Groups.Count < 2)
                {
                    continue;
                }

                string name = record.Groups[0].Value;
                string raw = record.Groups[1].Value;
                int at = Array.IndexOf(DxfDatabaseSummaryInfo.HeaderTexts, name);

                if (at >= 0)
                {
                    if (texts[at] == null)
                    {
                        texts[at] = DxfReader.Carets(raw);
                    }

                    hasHeaderSummary = true;
                    continue;
                }

                if (name == "$CUSTOMPROPERTYTAG" || name == "$CUSTOMPROPERTY")
                {
                    customPairs.Add(new KeyValuePair<string, string>(name, DxfReader.Carets(raw)));
                    hasHeaderSummary = true;
                }
                else if (name == "$HYPERLINKBASE")
                {
                    hyperlinkBase = DxfReader.Carets(raw);
                }
                else if (name == "$TDINDWG")
                {
                    editing = raw.Trim();
                }
                else if (name == "$TDCREATE")
                {
                    created = raw.Trim();
                }
                else if (name == "$TDUPDATE")
                {
                    updated = raw.Trim();
                }
            }

            if (!hasHeaderSummary)
            {
                return;
            }

            Section objects = Find("OBJECTS");
            Record root = objects?.Records.Find(r => !r.Dropped && r.Type == "DICTIONARY" && OwnerOf(r) == "0");

            if (root == null)
            {
                return;
            }

            var info = new DxfDatabaseSummaryInfo(
                texts,
                hyperlinkBase,
                DxfDatabaseSummaryInfo.PairCustomProperties(customPairs)
            );
            int entry = FindDictionaryEntry(root.Groups, "DWGPROPS", true);
            Record existing = entry < 0 ? null : ObjectAt(root.Groups[entry + 1].Value);

            if (
                existing != null
                && !existing.Dropped
                && existing.Type == "XRECORD"
                && Subclass(existing.Groups, "AcDbXrecord", out int marker, out int end)
            )
            {
                int start = marker + 1;

                if (start < end && existing.Groups[start].Code == 280)
                {
                    start++;
                }

                var kept = new List<DxfTypedValue>(end - start);

                for (int i = start; i < end; i++)
                {
                    kept.Add(DxfTypedValue.Read(existing.Groups[i].Code, existing.Groups[i].Value));
                }

                List<Group> replacement = SummaryGroups(info.Written(kept, editing, created, updated));
                existing.Groups.RemoveRange(start, end - start);
                existing.Groups.InsertRange(start, replacement);
                return;
            }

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

            root.Groups.InsertRange(insertAt, new[] { new Group(3, "DWGPROPS"), new Group(350, newHandle) });
            var groups = new List<Group>
            {
                new Group(0, "XRECORD"),
                new Group(5, newHandle),
                new Group(102, "{ACAD_REACTORS"),
                new Group(330, rootHandle),
                new Group(102, "}"),
                new Group(330, rootHandle),
                new Group(100, "AcDbXrecord"),
                Whole(280, 1),
            };
            groups.AddRange(SummaryGroups(info.Written(null, editing, created, updated)));
            _added.Add(new Record { Groups = groups });
        }

        private void MoveDwgPropsToHeaderSummary(Section header)
        {
            Section objects = Find("OBJECTS");
            Record root = objects?.Records.Find(r => !r.Dropped && r.Type == "DICTIONARY" && OwnerOf(r) == "0");
            int entry = root == null ? -1 : FindDictionaryEntry(root.Groups, "DWGPROPS", true);
            Record xrecord = entry < 0 ? null : ObjectAt(root.Groups[entry + 1].Value);

            if (
                xrecord == null
                || xrecord.Dropped
                || xrecord.Type != "XRECORD"
                || !Subclass(xrecord.Groups, "AcDbXrecord", out int marker, out int end)
            )
            {
                return;
            }

            int start = marker + 1;

            if (start < end && xrecord.Groups[start].Code == 280)
            {
                start++;
            }

            var data = new List<DxfTypedValue>(end - start);

            for (int i = start; i < end; i++)
            {
                data.Add(DxfTypedValue.Read(xrecord.Groups[i].Code, xrecord.Groups[i].Value));
            }

            DxfDatabaseSummaryInfo info = DxfDatabaseSummaryInfo.Read(data);
            header.Records.RemoveAll(r =>
                r.Groups.Count > 0 && Array.IndexOf(DxfDatabaseSummaryInfo.SummaryVariables, r.Groups[0].Value) >= 0
            );

            var added = new List<Record>();
            string[] texts = info.Texts;

            foreach (int i in DxfDatabaseSummaryInfo.HeaderTextOrder)
            {
                if (texts[i].Length > 0)
                {
                    var rec = new Record();
                    rec.Groups.Add(new Group(9, DxfDatabaseSummaryInfo.HeaderTexts[i]));
                    rec.Groups.Add(new Group(1, DxfReader.InCaretForm(texts[i])));
                    added.Add(rec);
                }
            }

            foreach (KeyValuePair<string, string> property in info.CustomProperties)
            {
                var tagRec = new Record();
                tagRec.Groups.Add(new Group(9, "$CUSTOMPROPERTYTAG"));
                tagRec.Groups.Add(new Group(1, DxfReader.InCaretForm(property.Key)));
                added.Add(tagRec);

                var valueRec = new Record();
                valueRec.Groups.Add(new Group(9, "$CUSTOMPROPERTY"));
                valueRec.Groups.Add(new Group(1, DxfReader.InCaretForm(property.Value)));
                added.Add(valueRec);
            }

            int after = header.Records.FindIndex(r => r.Groups.Count > 0 && r.Groups[0].Value == "$DWGCODEPAGE");

            if (after < 0)
            {
                after = header.Records.FindIndex(r => r.Groups.Count > 0 && r.Groups[0].Value == "$ACADVER");
            }

            header.Records.InsertRange(after >= 0 ? after + 1 : 0, added);

            if (info.HyperlinkBase.Length > 0)
            {
                string encodedBase = DxfReader.InCaretForm(info.HyperlinkBase);
                Record hb = header.Records.Find(r => r.Groups.Count > 0 && r.Groups[0].Value == "$HYPERLINKBASE");

                if (hb == null)
                {
                    var rec = new Record();
                    rec.Groups.Add(new Group(9, "$HYPERLINKBASE"));
                    rec.Groups.Add(new Group(1, encodedBase));
                    header.Records.Add(rec);
                }
                else if (hb.Groups.Count < 2)
                {
                    hb.Groups.Add(new Group(1, encodedBase));
                }
                else if (hb.Groups[1].Value.Length == 0)
                {
                    hb.Groups[1] = new Group(1, encodedBase);
                }
            }

            Drop(xrecord, _quiet);
        }

        private List<Group> SummaryGroups(IReadOnlyList<DxfTypedValue> data)
        {
            var groups = new List<Group>(data.Count);

            foreach (DxfTypedValue item in data)
            {
                if (
                    item.TypeCode == 90
                    && int.TryParse(item.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                )
                {
                    groups.Add(Whole(90, n));
                }
                else
                {
                    groups.Add(new Group(item.TypeCode, item.Value));
                }
            }

            return groups;
        }

        #endregion

        #region What goes

        // The kinds of entity AutoCAD writes an ACIS body in: its own text up to R2010, binary from R2013.
        private static readonly HashSet<string> Bodies = new HashSet<string>(StringComparer.Ordinal)
        {
            "3DSOLID",
            "REGION",
            "BODY",
            "SURFACE",
            "EXTRUDEDSURFACE",
            "LOFTEDSURFACE",
            "REVOLVEDSURFACE",
            "SWEPTSURFACE",
            "PLANESURFACE",
            "NURBSURFACE",
        };

        /// <summary>
        /// Picks the records the version cannot hold, and the tables it holds in another form: the visual styles unless the
        /// versions both are R2013 or later, whose form is one; every history of a solid before R2007, and across R2013 those
        /// that hold a spline; a body in binary before R2013; and a table on the other side of R2007.
        /// </summary>
        private void Plan()
        {
            bool tables = (_source >= 1021) != (_target >= 1021);
            HashSet<Record> histories =
                _target >= 1021 && (_source >= 1027) != (_target >= 1027) ? SplineHistories() : null;

            if (_target >= 1032 && _source < 1032)
            {
                JoinColumns();
            }

            foreach (string name in new[] { "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    // A surface whose curves have no form in the version was left out with the bodies, and is counted once.
                    if (record.Dropped)
                    {
                        continue;
                    }

                    string type = record.Type;

                    if (
                        type == "VISUALSTYLE"
                        && (
                            Style(_source) != Style(_target)
                            || (Style(_target) < 2 && IsListedVisualStyle(record.Groups))
                        )
                    )
                    {
                        if (!VisualStyle(record))
                        {
                            Drop(record, _left);
                        }
                    }
                    else if (
                        (type == "ACDBDETAILVIEWSTYLE" || type == "ACDBSECTIONVIEWSTYLE")
                        && (_source >= 1032) != (_target >= 1032)
                    )
                    {
                        ViewStyleRoundTrip(record);
                    }
                    else if (
                        (
                            type.StartsWith("ACSH_", StringComparison.Ordinal)
                            && (_target < 1021 || histories?.Contains(record) == true)
                        ) || (_target < 1027 && Bodies.Contains(type) && IsBinaryBody(record))
                    )
                    {
                        Drop(record, _left);
                    }
                    else if (tables && type == "ACAD_TABLE" && !(_target < 1021 ? TableDown(record) : TableUp(record)))
                    {
                        Block(record);
                    }
                    else if (tables && type == "DATALINK" && _target < 1021)
                    {
                        LinkDown(record);
                    }
                    else if (tables && type == "FIELD" && _target < 1021)
                    {
                        FieldDown(record);
                    }
                }
            }
        }

        /// <summary>
        /// The records of the histories of solids that hold a spline (a profile, a path or a section of a loft: group 92 or 93
        /// of 36, the count of its bits and the bits; a guide or a path of a loft under 96 or 98) as the entity itself in the bits of its version, which R2013 wrote
        /// another way. AutoCAD 2021 reads one of R2018 in a drawing of R2007 or R2010 without end, or takes all the memory
        /// there is, and one of R2010 in a drawing of R2018 as a spline of no points, so such a history is left out there,
        /// whole, and the others stay. The other entities a history holds (a circle, an ellipse, a polyline, an arc, a helix)
        /// have the same bits from R2007 to R2018. A history is its ACSH_HISTORY_CLASS, the graph it owns and the nodes the
        /// graph owns.
        /// </summary>
        private HashSet<Record> SplineHistories()
        {
            List<Record> objects = Find("OBJECTS")?.Records ?? new List<Record>();
            var named = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

            foreach (Record record in objects)
            {
                if (IsHistory(record) && HandleOf(record) is string handle)
                {
                    named[handle] = record;
                }
            }

            // The record at the top of the history a record is of; a chain of owners is no longer than the records are many.
            Record Top(Record record)
            {
                for (int i = 0; i < named.Count; i++)
                {
                    if (!(OwnerOf(record) is string owner && named.TryGetValue(owner, out Record above)))
                    {
                        break;
                    }

                    record = above;
                }

                return record;
            }

            var tops = new HashSet<Record>(objects.Where(r => IsHistory(r) && HoldsSpline(r)).Select(Top));
            return new HashSet<Record>(objects.Where(r => IsHistory(r) && tops.Contains(Top(r))));

            bool IsHistory(Record record) =>
                record.Type.StartsWith("ACSH_", StringComparison.Ordinal) || record.Type == "ACAD_EVALUATION_GRAPH";

            bool HoldsSpline(Record record) =>
                Enumerable
                    .Range(0, Math.Max(0, record.Groups.Count - 2))
                    .Any(i =>
                        (
                            record.Groups[i].Code == 92
                            || record.Groups[i].Code == 93
                            || record.Groups[i].Code == 96
                            || record.Groups[i].Code == 98
                        )
                        && record.Groups[i].Value.Trim() == "36"
                        && record.Groups[i + 2].Code == 310
                    );
        }

        /// <summary>
        /// The form of the visual styles of a version: one for R2000 to R2007, which differ by a group, another for R2010, and a
        /// third for R2013 and R2018, in which every property is written another way.
        /// </summary>
        private static int Style(int version) =>
            version < 1024 ? 0
            : version < 1027 ? 1
            : 2;

        /// <summary>
        /// Whether the ACIS body of a record is the binary of R2013 and later, which the record does not hold: it has the
        /// body's identity (2) in the data store of the file (ACDSDATA), or binary groups (310) of its own, and none of the lines
        /// of text (1) of R2010 and before.
        /// </summary>
        private static bool IsBinaryBody(Record record)
        {
            string subclass = string.Empty;
            bool binary = false;

            foreach (Group group in record.Groups)
            {
                if (group.Code == 1001)
                {
                    break;
                }

                if (group.Code == 100)
                {
                    subclass = group.Value;
                }
                else if (subclass == "AcDbModelerGeometry")
                {
                    if (group.Code == 1)
                    {
                        return false;
                    }

                    binary = binary || group.Code == 2 || group.Code == 310;
                }
            }

            return binary;
        }

        /// <summary>Marks a record as left out, its handle with it, counted under its type in a list.</summary>
        private void Drop(Record record, IDictionary<string, int> list)
        {
            record.Dropped = true;
            string handle = HandleOf(record);

            if (handle != null)
            {
                _dropped.Add(handle);
            }

            string type = record.Type;
            list[type] = list.TryGetValue(type, out int count) ? count + 1 : 1;
        }

        /// <summary>The handle of a record (group 5, or 105 of a dimension style), read before its first subclass marker; null where it has none.</summary>
        private static string HandleOf(Record record)
        {
            for (int i = 1; i < record.Groups.Count; i++)
            {
                Group group = record.Groups[i];

                if (group.Code == 100)
                {
                    return null;
                }

                if (group.Code == 5 || group.Code == 105)
                {
                    return group.Value.Trim();
                }
            }

            return null;
        }

        /// <summary>
        /// The handle of the record that owns a record: the first group 330 outside the lists of reactors and the extension
        /// dictionary (between <c>102 {</c> and <c>102 }</c>), read before its first subclass marker; null where there is none.
        /// </summary>
        private static string OwnerOf(Record record)
        {
            bool listed = false;

            for (int i = 1; i < record.Groups.Count; i++)
            {
                Group group = record.Groups[i];

                if (group.Code == 100)
                {
                    return null;
                }

                if (group.Code == 102)
                {
                    listed = group.Value.StartsWith("{", StringComparison.Ordinal);
                }
                else if (group.Code == 330 && !listed)
                {
                    return group.Value.Trim();
                }
            }

            return null;
        }

        /// <summary>
        /// Leaves out the objects that belong to the objects left out, those of a dictionary and the dictionaries below it, and
        /// so on down, as AutoCAD erases what an owner owns with it.
        /// </summary>
        private void Own()
        {
            Section objects = Find("OBJECTS");

            if (objects == null || (_dropped.Count == 0 && _owning.Count == 0))
            {
                return;
            }

            var owned = new Dictionary<string, List<Record>>(StringComparer.OrdinalIgnoreCase);
            var named = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

            foreach (Record record in objects.Records)
            {
                string handle = HandleOf(record);

                if (handle != null)
                {
                    named[handle] = record;
                }

                string owner = OwnerOf(record);

                if (owner == null)
                {
                    continue;
                }

                if (!owned.TryGetValue(owner, out List<Record> list))
                {
                    owned[owner] = list = new List<Record>();
                }

                list.Add(record);
            }

            var pending = new Queue<string>(_dropped);

            // The extension dictionaries of the tables made blocks go with what they hold.
            foreach (string handle in _owning)
            {
                if (named.TryGetValue(handle, out Record dictionary) && !dictionary.Dropped)
                {
                    Drop(dictionary, _quiet);
                    pending.Enqueue(handle);
                }
            }

            while (pending.Count > 0)
            {
                if (!owned.TryGetValue(pending.Dequeue(), out List<Record> list))
                {
                    continue;
                }

                foreach (Record record in list)
                {
                    if (!record.Dropped)
                    {
                        Drop(record, _quiet);
                        string handle = HandleOf(record);

                        if (handle != null)
                        {
                            pending.Enqueue(handle);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Takes the pointers to the records left out out of every record, and the dictionaries they leave empty with the
        /// pointers to those, until nothing points at what is gone.
        /// </summary>
        private void Clean()
        {
            if (_dropped.Count == 0)
            {
                return;
            }

            var gone = new HashSet<string>(_dropped, StringComparer.OrdinalIgnoreCase);

            while (gone.Count > 0)
            {
                var next = new List<Record>();

                foreach (Section section in _sections)
                {
                    if (section.Name == "HEADER" || section.Name == "CLASSES")
                    {
                        continue;
                    }

                    foreach (Record record in section.Records)
                    {
                        if (!record.Dropped && Unpoint(record, gone) && IsEmptyDictionary(record))
                        {
                            next.Add(record);
                        }
                    }
                }

                gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Record record in next)
                {
                    string handle = HandleOf(record);

                    if (handle != null && OwnerOf(record) != "0")
                    {
                        Drop(record, _quiet);
                        gone.Add(handle);
                    }
                }
            }
        }

        /// <summary>Whether a record is a dictionary with no entry left.</summary>
        private static bool IsEmptyDictionary(Record record)
        {
            if (record.Type != "DICTIONARY")
            {
                return false;
            }

            foreach (Group group in record.Groups)
            {
                if (group.Code == 3)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Takes the pointers to records that are gone out of a record: a group of the codes of a pointer (330 to 369, 390 to
        /// 399, 480, 481) naming one, with the name before it in a dictionary, and the whole of the list of the extension
        /// dictionary where its one pointer goes. A record AutoCAD reads by the place of its groups keeps a pointer of its
        /// data there, naming nothing (see <see cref="ReadByPlace"/>), and so does extended data (1005), as an INSERT of
        /// another drawing writes it. True where it left a dictionary with nothing in it.
        /// </summary>
        private bool Unpoint(Record record, HashSet<string> gone)
        {
            List<Group> groups = record.Groups;
            List<Group> kept = null;
            bool data = false;
            bool dictionary = record.Type == "DICTIONARY" || record.Type == "ACDBDICTIONARYWDFLT";
            bool defaultDictionary = record.Type == "ACDBDICTIONARYWDFLT";
            bool sortents = record.Type == "SORTENTSTABLE";
            bool hatch = record.Type == "HATCH";
            bool inHatchBody = false;
            bool byPlace = ReadByPlace(record.Type);
            bool head = true;
            int droppedDefaultAt = -1;

            for (int i = 1; i < groups.Count; i++)
            {
                Group group = groups[i];
                data = data || group.Code == 1001;
                head = head && group.Code != 100;

                if (!data && hatch && group.Code == 100)
                {
                    inHatchBody = group.Value == "AcDbHatch";
                }

                bool named = data ? group.Code == 1005 : IsPointer(group.Code);

                if (!named || !gone.Contains(group.Value.Trim()))
                {
                    kept?.Add(group);
                    continue;
                }

                if (kept == null)
                {
                    kept = groups.GetRange(0, i);
                }

                int beforeAt = kept.Count - 1;

                while (beforeAt >= 0 && kept[beforeAt].Code == 999)
                {
                    beforeAt--;
                }

                Group before = beforeAt >= 0 ? kept[beforeAt] : default;

                if (data || (byPlace && !head))
                {
                    kept.Add(new Group(group.Code, "0"));
                }
                else if (dictionary && (group.Code == 350 || group.Code == 360) && beforeAt >= 0 && before.Code == 3)
                {
                    // An entry of a dictionary: its name (3) before its pointer goes with it.
                    kept.RemoveAt(beforeAt);
                    record.Lost = true;
                }
                else if (defaultDictionary && group.Code == 340)
                {
                    // Remember where the default pointer stood so we can re-point it to a remaining entry.
                    droppedDefaultAt = kept.Count;
                }
                else if (sortents && group.Code == 331)
                {
                    // Each SORTENTSTABLE entry is a (331 entity handle, 5 sort handle) pair, possibly separated by 999 comments.
                    int next = i + 1;

                    while (next < groups.Count && groups[next].Code == 999)
                    {
                        next++;
                    }

                    if (next < groups.Count && groups[next].Code == 5)
                    {
                        i = next;
                    }
                }
                else if (inHatchBody && group.Code == 330)
                {
                    // Each HATCH loop prefixes its source boundary 330 handles with a 97 count.
                    int countAt = kept.Count - 1;

                    while (countAt >= 0 && (kept[countAt].Code == 330 || kept[countAt].Code == 999))
                    {
                        countAt--;
                    }

                    if (
                        countAt >= 0
                        && kept[countAt].Code == 97
                        && Number(kept[countAt].Value, out int count)
                        && count > 0
                    )
                    {
                        kept[countAt] = Whole(97, count - 1);
                    }
                }
                else if (
                    group.Code == 360
                    && beforeAt >= 0
                    && before.Code == 102
                    && before.Value == "{ACAD_XDICTIONARY"
                )
                {
                    int closeAt = i + 1;

                    while (closeAt < groups.Count && groups[closeAt].Code == 999)
                    {
                        closeAt++;
                    }

                    if (closeAt < groups.Count && groups[closeAt].Code == 102 && groups[closeAt].Value == "}")
                    {
                        // The extension dictionary has the one pointer: the list goes whole.
                        kept.RemoveAt(beforeAt);
                        i = closeAt;
                    }
                }
            }

            if (droppedDefaultAt >= 0 && kept != null)
            {
                string replacement = "0";

                for (int k = 1; k < kept.Count; k++)
                {
                    if (kept[k].Code == 350 || kept[k].Code == 360)
                    {
                        int prev = k - 1;

                        while (prev >= 0 && kept[prev].Code == 999)
                        {
                            prev--;
                        }

                        if (prev >= 0 && kept[prev].Code == 3)
                        {
                            replacement = kept[k].Value;
                            break;
                        }
                    }
                }

                kept.Insert(droppedDefaultAt, new Group(340, replacement));
            }

            if (kept != null)
            {
                record.Groups = kept;
            }

            return record.Lost;
        }

        /// <summary>
        /// Whether AutoCAD reads the data of a kind of record by the place of its groups, so that a pointer taken out of it
        /// makes AutoCAD refuse the drawing ("Premature end of object", "Xdata wasn't read"): the associative records, the
        /// parameters, actions and tables of a dynamic block, an association of a dimension, the history of a solid and the
        /// solid that points at it, the context data of an annotative object, and an xrecord. Measured in AutoCAD 2021 with
        /// one pointer at a time taken out of every kind a sample drawing holds; with 0 in its place each opens.
        /// </summary>
        private static bool ReadByPlace(string type) =>
            type.StartsWith("ACDBASSOC", StringComparison.Ordinal)
            || (type.StartsWith("BLOCK", StringComparison.Ordinal) && type != "BLOCK" && type != "BLOCK_RECORD")
            || type.EndsWith("OBJECTCONTEXTDATA_CLASS", StringComparison.Ordinal)
            || type == "DIMASSOC"
            || type == "XRECORD"
            || type == "3DSOLID"
            || type == "ACSH_HISTORY_CLASS";

        private static bool IsPointer(int code) =>
            (code >= 330 && code <= 369) || (code >= 390 && code <= 399) || code == 480 || code == 481;

        #endregion

        #region The classes

        /// <summary>
        /// The classes with how many objects of each the file has, from R2004 on (91), as AutoCAD counts them, which it opens no
        /// drawing without; none before.
        /// </summary>
        private void Classes()
        {
            Section classes = Find("CLASSES");

            if (classes == null)
            {
                return;
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (string name in new[] { "BLOCKS", "ENTITIES", "OBJECTS" })
            {
                Section section = Find(name);

                if (section == null)
                {
                    continue;
                }

                foreach (Record record in section.Records)
                {
                    if (!record.Dropped)
                    {
                        string type = record.Type;
                        counts[type] = counts.TryGetValue(type, out int count) ? count + 1 : 1;
                    }
                }
            }

            // R2000 lists the classes of its layouts and place holders; R2004 and later have them built in.
            var builtIn = new[] { new[] { "ACDBPLACEHOLDER", "AcDbPlaceHolder" }, new[] { "LAYOUT", "AcDbLayout" } };

            foreach (string[] kind in builtIn)
            {
                int listed = classes.Records.FindIndex(r => r.Groups.Exists(g => g.Code == 1 && g.Value == kind[0]));

                if (_target >= 1018 && listed >= 0)
                {
                    classes.Records.RemoveAt(listed);
                }
                else if (_target < 1018 && listed < 0 && counts.ContainsKey(kind[0]))
                {
                    var made = new Record();
                    made.Groups.Add(new Group(0, "CLASS"));
                    made.Groups.Add(new Group(1, kind[0]));
                    made.Groups.Add(new Group(2, kind[1]));
                    made.Groups.Add(new Group(3, "ObjectDBX Classes"));
                    made.Groups.Add(Whole(90, 0));
                    made.Groups.Add(Whole(280, 0));
                    made.Groups.Add(Whole(281, 0));
                    classes.Records.Add(made);
                }
            }

            // A variable kept out of the header needs the class of the object that keeps it.
            if (
                _keptVariables
                && !classes.Records.Exists(r => r.Groups.Exists(g => g.Code == 1 && g.Value == "DICTIONARYVAR"))
            )
            {
                var made = new Record();
                made.Groups.Add(new Group(0, "CLASS"));
                made.Groups.Add(new Group(1, "DICTIONARYVAR"));
                made.Groups.Add(new Group(2, "AcDbDictionaryVar"));
                made.Groups.Add(new Group(3, "ObjectDBX Classes"));
                made.Groups.Add(Whole(90, 0));
                made.Groups.Add(Whole(280, 0));
                made.Groups.Add(Whole(281, 0));
                classes.Records.Add(made);
            }

            // The data tables made for the cells of a table going to R2000 or R2004 need their class.
            string dataTable = _target < 1018 ? "ACDBDATATABLE" : "DATATABLE";

            if (
                counts.ContainsKey(dataTable)
                && !classes.Records.Exists(r =>
                    r.Groups.Exists(g => g.Code == 1 && (g.Value == "ACDBDATATABLE" || g.Value == "DATATABLE"))
                )
            )
            {
                var made = new Record();
                made.Groups.Add(new Group(0, "CLASS"));
                made.Groups.Add(new Group(1, dataTable));
                made.Groups.Add(new Group(2, "AcDbDataTable"));
                made.Groups.Add(new Group(3, "ObjectDBX Classes"));
                made.Groups.Add(Whole(90, 0));
                made.Groups.Add(Whole(280, 0));
                made.Groups.Add(Whole(281, 0));
                classes.Records.Add(made);
            }

            foreach (Record record in classes.Records)
            {
                if (record.Dropped)
                {
                    continue;
                }

                string dxfName = null;
                int counted = -1;
                int proxy = -1;

                for (int i = 0; i < record.Groups.Count; i++)
                {
                    Group group = record.Groups[i];

                    if (group.Code == 1)
                    {
                        dxfName = group.Value;

                        // The class of a table's round trip is named another way in R2000 than from R2004.
                        if (dxfName == "ACDBDATATABLE" || dxfName == "DATATABLE")
                        {
                            dxfName = _target < 1018 ? "ACDBDATATABLE" : "DATATABLE";
                            record.Groups[i] = new Group(1, dxfName);
                        }
                    }
                    else if (group.Code == 90)
                    {
                        proxy = i;
                    }
                    else if (group.Code == 91)
                    {
                        counted = i;
                    }
                }

                if (_target < 1018)
                {
                    if (counted >= 0)
                    {
                        record.Groups.RemoveAt(counted);
                    }

                    continue;
                }

                counts.TryGetValue(dxfName ?? string.Empty, out int total);
                Group made = Whole(91, total);

                if (counted >= 0)
                {
                    record.Groups[counted] = made;
                }
                else
                {
                    record.Groups.Insert(proxy >= 0 ? proxy + 1 : record.Groups.Count, made);
                }
            }
        }

        #endregion

        #region What was said

        /// <summary>Adds what was left out to a count by type; nothing where there is none to add it to.</summary>
        private void CountLeft(IDictionary<string, int> left)
        {
            if (left == null)
            {
                return;
            }

            foreach (KeyValuePair<string, int> pair in _left)
            {
                left[pair.Key] = left.TryGetValue(pair.Key, out int count) ? count + pair.Value : pair.Value;
            }
        }

        /// <summary>Tells what was left out and what was replaced, a sentence each, the kinds in order.</summary>
        private void Say(IList<string> said)
        {
            if (_left.Count > 0)
            {
                said.Add(
                    "Left out of the drawing, which "
                        + DxfVersions.Name(_target)
                        + " cannot hold as it is: "
                        + string.Join(", ", Counted(_left))
                        + "."
                );
            }

            foreach (KeyValuePair<string, int> block in _ofSpaceName.OrderBy(b => b.Key, StringComparer.Ordinal))
            {
                said.Add(
                    "The block "
                        + block.Key
                        + ", whose name "
                        + DxfVersions.Name(_target)
                        + " gives to a space, was left out with its "
                        + block.Value.ToString(CultureInfo.InvariantCulture)
                        + (block.Value == 1 ? " entity" : " entities")
                        + ", as AutoCAD leaves it out: an INSERT of it shows nothing."
                );
            }

            if (_broken.Count > 0)
            {
                said.Add(
                    "Written as the lines, texts and polylines each breaks into, which "
                        + DxfVersions.Name(_target)
                        + " holds: "
                        + string.Join(", ", Counted(_broken))
                        + "."
                );
            }

            if (_unmeasured.Count > 0)
            {
                said.Add(UnmeasuredSaid());
            }

            if (_pictureless > 0)
            {
                said.Add(
                    "Dimensions with no picture block, which "
                        + DxfVersions.Name(_target)
                        + " draws them by, are written with an empty one and show nothing until they are drawn anew: "
                        + _pictureless.ToString(CultureInfo.InvariantCulture)
                        + " DIMENSION."
                );
            }

            if (_rewritten.Count > 0)
            {
                said.Add(
                    "Names "
                        + DxfVersions.Name(_target)
                        + " does not hold are written as it allows them: "
                        + string.Join(", ", _rewritten)
                        + "."
                );
            }

            if (_plan != null && _plan.Renamed.Count > 0)
            {
                said.Add(
                    "Dynamic blocks, which "
                        + DxfVersions.Name(_target)
                        + " does not have, are written as the anonymous blocks they are drawn with: "
                        + string.Join(
                            ", ",
                            _plan
                                .Renamed.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
                                .Select(r => r.Key + " as " + r.Value)
                        )
                        + "."
                );
            }

            if (_plan != null && _plan.Skipped.Count > 0)
            {
                said.Add(
                    "Edges that are splines, which the lines of a REGION or a 3DSOLID in "
                        + DxfVersions.Name(_target)
                        + " do not hold, are left out of them: "
                        + string.Join(", ", Counted(_plan.Skipped))
                        + "."
                );
            }

            if (_replaced.Count > 0)
            {
                said.Add(
                    "Replaced by the block each is drawn with, written as "
                        + DxfVersions.Name(_target)
                        + " cannot write it: "
                        + string.Join(", ", Counted(_replaced))
                        + "."
                );
            }
        }

        private static IEnumerable<string> Counted(IDictionary<string, int> list)
        {
            foreach (KeyValuePair<string, int> pair in list)
            {
                yield return pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture);
            }
        }

        #endregion
    }
}
