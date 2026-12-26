using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    // A drawing of R13 or later that lacks what AutoCAD 2021 opens a file with, completed from the empty drawing of its
    // version, as the DWG writer completes it (DwgFileWriter.EnsureRequiredTables) and as a drawing of R12 is brought up:
    // what is there stays, what is missing is put in.
    internal sealed partial class DxfVersionConverter
    {
        /// <summary>
        /// The drawing of the file with what AutoCAD 2021 needs and it lacks put in (<see cref="DxfFile.LacksForAutoCad"/>),
        /// as a file of its own; null where there is nothing to put in.
        /// </summary>
        /// <param name="source">The drawing, of R13 or later.</param>
        /// <param name="version">Its version, as 1032.</param>
        /// <param name="skeleton">The text of the empty drawing of the version, of R2000 for an older one.</param>
        /// <exception cref="OverflowException">Thrown when a handle of the drawing leaves no room for new ones.</exception>
        internal static DxfFile Complete(DxfFile source, int version, string skeleton)
        {
            var read = new DxfVersionConverter(version, false);
            read.Read(source, null);
            read._lineEnd = source.LineEndText;
            var made = new DxfVersionConverter(version, false);

            // A drawing that lost its table styles with its objects keeps its tables: they are given one to name.
            List<Record> records = read._sections.SelectMany(s => s.Records).ToList();
            bool styleless =
                records.Exists(r => r.Type == "ACAD_TABLE") && !records.Exists(r => r.Type == "TABLESTYLE");
            made.Read(styleless ? DxfDatabase.WithTableStyle(skeleton) : skeleton);

            if (version < 1015)
            {
                made.WithoutR2000();
            }

            if (!new R12Upgrade(read, made, CancellationToken.None).Complete(source.SeedPastHandles()))
            {
                return null;
            }

            return read.Written();
        }

        /// <summary>
        /// Whether AutoCAD 2021 refuses a file whose table holds a record of the name, or whose record names it: an ordinary
        /// space at either end, a control character or a delete, a ^ before anything but a space, one of
        /// &lt; &gt; / \ " : ; ? * = , ` in it, a * before the name of anything but a layer, or a | in the name of anything but
        /// a layer, at either end of a layer's too. Measured character by character; a no-break or an ideographic space is part of a name.
        /// </summary>
        internal static bool RefusedName(string table, string written)
        {
            string name = DxfReader.Decode(written);

            if (name.Length == 0)
            {
                return false;
            }

            if (name.Trim(' ').Length != name.Length)
            {
                return true;
            }

            for (int i = table == "LAYER" && name[0] == '*' ? 1 : 0; i < name.Length; i++)
            {
                char c = name[i];

                // ^I and the like are how a DXF writes a control character, "^ " how it writes a caret.
                if (
                    c < ' '
                    || c == '\x7f'
                    || "<>/\\\":;?*=,`".IndexOf(c) >= 0
                    || (c == '^' && !(i + 1 < name.Length && name[i + 1] == ' '))
                )
                {
                    return true;
                }
            }

            int bar = name.IndexOf('|');

            return bar >= 0 && (table != "LAYER" || bar == 0 || name[name.Length - 1] == '|');
        }

        /// <summary>
        /// Whether a name a group writes is that of one of the records: a name with ordinary spaces at its ends is none,
        /// though the reader of a record takes them off.
        /// </summary>
        internal static bool HasRecord(HashSet<string> records, string written)
        {
            string name = DxfReader.Decode(written);
            return name.Trim(' ').Length == name.Length && records.Contains(name.Trim());
        }

        /// <summary>
        /// The drawing with <c>$HANDSEED</c> written as given and nothing else changed; null where the header has none.
        /// </summary>
        internal static DxfFile RaiseSeed(DxfFile source, ulong next)
        {
            var read = new DxfVersionConverter(DxfVersions.Number(source.Version), false);
            read.Read(source, null);
            read._lineEnd = source.LineEndText;
            Record seed = read.Find("HEADER")
                ?.Records.Find(r => r.Groups[0].Value == "$HANDSEED" && r.Groups.Count > 1);

            if (seed == null)
            {
                return null;
            }

            seed.Groups[1] = new Group(5, next.ToString("X", CultureInfo.InvariantCulture));
            return read.Written();
        }

        /// <summary>
        /// A drawing of R2000 without the true colours and names of colours of books its tables, table styles and cell style
        /// maps hold, as one opened from a DWG does: AutoCAD 2021 discards a DXF of R2000 with them in the content of a table
        /// or a cell style map, and loses the first cell style of a table style. Null where there is none.
        /// </summary>
        internal static DxfFile WithoutTableColoursOfR2004(DxfFile source)
        {
            var read = new DxfVersionConverter(DxfVersions.Number("AC1015"), false);
            read.Read(source, null);
            read._lineEnd = source.LineEndText;
            bool any = false;

            foreach (Record record in read._sections.SelectMany(s => s.Records))
            {
                if (DxfFile.IsOfTable(record.Type) && record.Groups.Exists(g => g.Code >= 420 && g.Code <= 437))
                {
                    read.Trim(record, record.Type);
                    any = true;
                }
            }

            return any ? read.Written() : null;
        }

        /// <summary>
        /// A drawing of before R2013 with the actions and networks of its associations that are in the form of R2013 given that of its
        /// version: the action at version 1, the parameters and values of an array's or a center mark's action in its body,
        /// the edges and vertices they work from without the numbers R2013 adds. What made them wrote one form for every
        /// version; AutoCAD 2021 refuses that in a drawing of R2010. Null where there is none.
        /// </summary>
        internal static DxfFile ActionsOfBefore2013(DxfFile source)
        {
            if (!source.HasActionsOfR2013())
            {
                return null;
            }

            var read = new DxfVersionConverter(DxfVersions.Number(source.Version), false);
            read.Read(source, null);
            read._lineEnd = source.LineEndText;

            foreach (Record record in read._sections.SelectMany(s => s.Records))
            {
                if (record.Type == "ACDBASSOCACTION" || record.Type == "ACDBASSOCNETWORK")
                {
                    read.ActionDown(record);
                }
                else if (IsActionParameter(record.Type))
                {
                    read.ActionParameter(record, true);
                }
            }

            return read.Written();
        }

        /// <summary>Whether a record is an edge, a path or a point an action works from.</summary>
        internal static bool IsActionParameter(string type) =>
            type == "ACDBASSOCEDGEACTIONPARAM"
            || type == "ACDBASSOCPATHACTIONPARAM"
            || type == "ACDBASSOCVERTEXACTIONPARAM";

        /// <summary>Whether <see cref="ActionParameter"/> would change the parameter of these groups going before R2013.</summary>
        internal static bool IsParameterOfR2013(string type, IEnumerable<DxfTypedValue> groups)
        {
            var record = new Record();
            record.Groups.Add(new Group(0, type));
            record.Groups.AddRange(groups.Select(g => new Group(g.TypeCode, g.Value)));
            int count = record.Groups.Count;
            new DxfVersionConverter(DxfVersions.Number("AC1024"), false).ActionParameter(record, true);
            return record.Groups.Count != count;
        }

        private DxfFile Written()
        {
            byte[] bytes = WriteBytes(out int length, out string kept, out _);
            return bytes != null ? DxfFile.OpenText(bytes, length) : DxfFile.Parse(kept);
        }

        /// <summary>
        /// The drawing of R12 with what AutoCAD 2021 refuses it without: the extended data of ACAD MVIEW given to each
        /// viewport without it (its view the paper it covers, seen from above at a scale of 1), and a record to each layer
        /// extended data names and the table of layers lacks. Null where nothing is lacking.
        /// </summary>
        internal static DxfFile RepairR12(DxfFile source)
        {
            var read = new DxfVersionConverter(DxfVersions.R12, false);
            read.Read(source, null);
            read._lineEnd = source.LineEndText;
            bool given = false;

            foreach (Record record in read._sections.SelectMany(s => s.Records))
            {
                if (record.Type != "VIEWPORT" || record.Groups.Exists(g => g.Code == 1000 && g.Value == "MVIEW"))
                {
                    continue;
                }

                // The centre of the view is that of the viewport, its height the viewport's.
                var view = new Record();
                view.Groups.AddRange(record.Groups);

                foreach ((int from, int to) in new[] { (10, 12), (20, 22), (41, 45) })
                {
                    int at = record.Groups.FindIndex(g => g.Code == from);

                    if (at >= 0)
                    {
                        view.Groups.Add(new Group(to, record.Groups[at].Value));
                    }
                }

                List<Group> made = read.Viewport(view, new Dictionary<string, string>()).Groups;
                record.Groups.AddRange(made.Skip(made.FindIndex(g => g.Code == 1001)));
                given = true;
            }

            given |= read.AddNamedLayersOfR12();
            given |= read.SeedR12(source);
            return given ? read.Written() : null;
        }

        // The names of the external references the drawing holds, those laid over among them (a BLOCK with 4 or 8 in 70).
        private HashSet<string> References()
        {
            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Record block in Find("BLOCKS")?.Records ?? new List<Record>())
            {
                if (
                    block.Type == "BLOCK"
                    && int.TryParse(block.Groups.Find(g => g.Code == 70).Value?.Trim(), out int flags)
                    && (flags & (4 | 8)) != 0
                )
                {
                    references.Add(DxfReader.NameOf(block.Groups.Find(g => g.Code == 2).Value ?? string.Empty));
                }
            }

            return references;
        }

        // AutoCAD 2021 reads the handles of a drawing of R12 by its $HANDSEED: without one it gives new ones, and what names
        // a handle no longer names the same. A drawing that has handles is given the variable, and $HANDLING with it, unless
        // an entity of the ENTITIES section has none, or a record has 0 or that of another: given the variable, AutoCAD
        // discards such a file.
        private bool SeedR12(DxfFile source)
        {
            Section header = Find("HEADER");

            if (
                header?.Records.Exists(r => r.Groups[0].Value == "$HANDSEED") == true
                || !source.WritesHandles
                || !_sections.Any(s => s.Name != "HEADER" && s.Records.Any(r => HandleOf(r) != null))
                || Find("ENTITIES")?.Records.Any(r => HandleOf(r) == null) == true
            )
            {
                return false;
            }

            // The 5 of a DIMSTYLE of R12 is the name of an arrowhead.
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { string.Empty };

            if (
                _sections
                    .Where(s => s.Name != "HEADER")
                    .SelectMany(s => s.Records)
                    .Where(r => r.Type != "DIMSTYLE")
                    .Select(HandleOf)
                    .Any(h => h != null && !held.Add(h.TrimStart('0')))
            )
            {
                return false;
            }

            if (header == null)
            {
                header = new Section("HEADER");
                _sections.Insert(0, header);
            }

            foreach (
                (string name, int code, string value) in new[]
                {
                    ("$HANDLING", 70, "1"),
                    ("$HANDSEED", 5, source.SeedPastHandles().ToString("X", CultureInfo.InvariantCulture)),
                }
            )
            {
                header.Records.RemoveAll(r => r.Groups[0].Value == name);
                var variable = new Record();
                variable.Groups.Add(new Group(9, name));
                variable.Groups.Add(new Group(code, value));
                header.Records.Add(variable);
            }

            return true;
        }

        // A record of R12 for each layer extended data names and the table of layers lacks.
        private bool AddNamedLayersOfR12()
        {
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0" };
            Section tables = Find("TABLES");

            foreach (Record record in tables?.Records ?? new List<Record>())
            {
                if (record.Type == "LAYER")
                {
                    held.Add(record.Groups.Find(g => g.Code == 2).Value ?? string.Empty);
                }
            }

            var lacking = new List<string>();
            HashSet<string> references = References();
            bool pointed = false;

            foreach (Record record in _sections.SelectMany(s => s.Records))
            {
                for (int i = 0; i < record.Groups.Count; i++)
                {
                    Group group = record.Groups[i];

                    if (group.Code != 1003 || group.Value.Length == 0)
                    {
                        continue;
                    }

                    string name = group.Value;

                    // A name AutoCAD refuses for the spaces at its ends is the name without them; any other gets no record,
                    // and the data names layer 0 instead. So does that of a layer of a reference that is not there, which
                    // AutoCAD 2021 discards a drawing of R12 for.
                    if (!HasRecord(held, name))
                    {
                        int bar = name.IndexOf('|');

                        if (RefusedName("LAYER", name))
                        {
                            name = RefusedName("LAYER", name.Trim(' ')) ? "0" : name.Trim(' ');
                        }
                        else if (bar >= 0 && !references.Contains(name.Substring(0, bar)))
                        {
                            name = "0";
                        }

                        if (name != group.Value)
                        {
                            record.Groups[i] = new Group(1003, name);
                            pointed = true;
                        }
                    }

                    if (name.Length > 0 && held.Add(name))
                    {
                        lacking.Add(name);
                    }
                }
            }

            if (lacking.Count == 0)
            {
                return pointed;
            }

            if (tables == null)
            {
                tables = new Section("TABLES");
                int before = _sections.FindIndex(s => s.Name == "BLOCKS" || s.Name == "ENTITIES");
                _sections.Insert(before < 0 ? _sections.Count : before, tables);
            }

            int head = tables.Records.FindIndex(r =>
                r.Type == "TABLE" && r.Groups.Exists(g => g.Code == 2 && g.Value == "LAYER")
            );

            if (head < 0)
            {
                head = tables.Records.Count;

                foreach ((string type, string name) in new[] { ("TABLE", "LAYER"), ("ENDTAB", null) })
                {
                    var record = new Record();
                    record.Groups.Add(new Group(0, type));

                    if (name != null)
                    {
                        record.Groups.Add(new Group(2, name));
                        record.Groups.Add(new Group(70, "0"));
                    }

                    tables.Records.Add(record);
                }
            }

            int end = tables.Records.FindIndex(head, r => r.Type == "ENDTAB");

            foreach (string name in lacking)
            {
                var layer = new Record();
                layer.Groups.Add(new Group(0, "LAYER"));
                layer.Groups.Add(new Group(2, name));
                layer.Groups.Add(new Group(70, "0"));
                layer.Groups.Add(new Group(62, "7"));
                layer.Groups.Add(new Group(6, "CONTINUOUS"));
                tables.Records.Insert(end++, layer);
            }

            List<Group> groups = tables.Records[head].Groups;
            int count = groups.FindIndex(g => g.Code == 70);

            if (count >= 0)
            {
                groups[count] = new Group(70, (end - head - 1).ToString(CultureInfo.InvariantCulture));
            }

            return true;
        }

        // What R2000 brought to the empty drawing, taken out of it for a drawing of R13 or R14: the layouts, the plot styles
        // and the groups of their records, at which AutoCAD 2021 stops reading a file of R14.
        private void WithoutR2000()
        {
            Find("CLASSES")?.Records.Clear();
            List<Record> objects = Find("OBJECTS").Records;
            var gone = new HashSet<string>(
                objects
                    .Where(r => r.Type == "LAYOUT" || r.Type == "ACDBDICTIONARYWDFLT" || r.Type == "ACDBPLACEHOLDER")
                    .Select(HandleOf),
                StringComparer.OrdinalIgnoreCase
            );
            Record root = objects[0];

            foreach (string name in new[] { "ACAD_LAYOUT", "ACAD_PLOTSTYLENAME" })
            {
                int at = root.Groups.FindIndex(g => g.Code == 3 && g.Value == name);

                if (at >= 0)
                {
                    gone.Add(root.Groups[at + 1].Value);
                    root.Groups.RemoveRange(at, 2);
                }
            }

            objects.RemoveAll(r => gone.Contains(HandleOf(r)));

            foreach (Record record in Find("TABLES").Records)
            {
                if (record.Type == "BLOCK_RECORD")
                {
                    record.Groups.RemoveAll(g => g.Code == 340 || g.Code == 280 || g.Code == 281);
                }
                else if (record.Type == "LAYER")
                {
                    record.Groups.RemoveAll(g => g.Code == 370 || g.Code == 390);
                }
                else if (record.Type == "TABLE")
                {
                    record.Groups.RemoveAll(g => g.Code == 71 || (g.Code == 100 && g.Value == "AcDbDimStyleTable"));
                }
            }
        }

        private sealed partial class R12Upgrade
        {
            private static readonly string[] SectionOrder =
            {
                "HEADER",
                "CLASSES",
                "TABLES",
                "BLOCKS",
                "ENTITIES",
                "OBJECTS",
            };

            // The nine tables in AutoCAD's order, each with the records it is given where it has none of the name.
            private static readonly (string Table, string[] Records)[] Completed =
            {
                ("VPORT", new[] { "*Active" }),
                ("LTYPE", new[] { "ByBlock", "ByLayer", "Continuous" }),
                ("LAYER", new[] { "0" }),
                ("STYLE", new[] { "Standard" }),
                ("VIEW", new string[0]),
                ("UCS", new string[0]),
                ("APPID", new[] { "ACAD" }),
                ("DIMSTYLE", new[] { "Standard" }),
                ("BLOCK_RECORD", new[] { "*Model_Space", "*Paper_Space" }),
            };

            // Whether anything was put into the drawing.
            private bool _changed;

            // The named object dictionary of the drawing where entries of it named no object.
            private Record _repaired;

            // The handles the records of the drawing have, and the block record handles its records name, by the block.
            private readonly HashSet<string> _taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _owners = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );

            /// <summary>Puts into the drawing read what it lacks; false where it lacks nothing.</summary>
            internal bool Complete(ulong firstFree)
            {
                _to._lineEnd = _from._lineEnd;
                _from._length = _from._length * 2;

                ulong top = 0;

                foreach (Record record in _from._sections.Where(s => s.Name != "HEADER").SelectMany(s => s.Records))
                {
                    if (HandleOf(record) is string own && Hex(own, out ulong handle) && handle < DxfFile.LastSeed)
                    {
                        top = Math.Max(top, handle);
                    }
                }

                Section header = _from.Find("HEADER") ?? Ensure("HEADER");
                // A handle no seed can lie past is left as it is, and the new ones go on from the others.
                NumberHandles(header, true);
                _next = Math.Max(_next, firstFree == 0 ? 0 : firstFree - 1);
                ShiftSkeleton();
                Unclash();

                // The handles of the records there are stay theirs: a record converted keeps its own.
                string skeletonModel = TableRecord("BLOCK_RECORD", "*Model_Space");
                string skeletonPaper = TableRecord("BLOCK_RECORD", "*Paper_Space");

                if (_from.Find("CLASSES") == null)
                {
                    Ensure("CLASSES").Records.AddRange(_to.Find("CLASSES").Records);
                }

                if (!header.Records.Exists(r => r.Groups[0].Value == "$ACADVER"))
                {
                    var version = new Record();
                    version.Groups.Add(new Group(9, "$ACADVER"));
                    version.Groups.Add(new Group(1, DxfVersions.Name(_to._target)));
                    header.Records.Insert(0, version);
                    _changed = true;
                }

                Owners();
                List<Record> objects = Objects();
                Dictionary<string, List<Record>> tables = CompletedTables();
                Referenced(tables);
                Blocks(tables);
                _modelRecord = HandleOfName(tables["BLOCK_RECORD"], "*Model_Space");
                _paperRecord = HandleOfName(tables["BLOCK_RECORD"], "*Paper_Space");

                foreach (Record layer in tables["LAYER"].Skip(1))
                {
                    _layerHandles[NameOf(layer)] = HandleOf(layer);
                }

                Section entities = Ensure("ENTITIES");
                Complete(entities.Records, null, false);
                TakeIn(objects, skeletonModel, skeletonPaper);
                Link(objects, tables["BLOCK_RECORD"], skeletonModel, skeletonPaper);
                Store(tables);

                // With the objects lost, what named them names nothing.
                if (objects.Count > 0 || _repaired != null)
                {
                    DropDangling();
                }

                Record seed = header.Records.Find(r => r.Groups[0].Value == "$HANDSEED" && r.Groups.Count > 1);
                // A seed past every handle there was stays, however great.
                ulong given = 0;
                bool low =
                    seed == null || !Hex(seed.Groups[1].Value, out given) || given <= top || given > DxfFile.LastSeed;

                if (!_changed && !low)
                {
                    return false;
                }

                _next = Math.Max(Math.Max(_next, top + 1), low ? 0 : given);

                if (seed == null)
                {
                    seed = new Record();
                    seed.Groups.Add(new Group(9, "$HANDSEED"));
                    seed.Groups.Add(new Group(5, Text(_next)));
                    header.Records.Add(seed);
                }
                else
                {
                    seed.Groups[1] = new Group(5, Text(_next));
                }

                return true;
            }

            // AutoCAD 2021 discards a file that gives a handle twice, or a table the handle 0: the later record of a handle,
            // and such a table, are given new ones, and what names the handle names the record that had it first. The records
            // of a table of handle 0 name their new owner.
            private void Unclash()
            {
                var held = new HashSet<ulong>();
                string table = null;

                foreach (Record record in _from._sections.Where(s => s.Name != "HEADER").SelectMany(s => s.Records))
                {
                    int code = HandleCode(record);
                    int at = record.Groups.FindIndex(g => g.Code == code);

                    if (record.Type == "ENDTAB")
                    {
                        table = null;
                    }

                    if (
                        at >= 0
                        && at < DataStart(record)
                        && Hex(record.Groups[at].Value, out ulong handle)
                        && (handle == 0 ? record.Type == "TABLE" : !held.Add(handle))
                    )
                    {
                        string given = New();
                        record.Groups[at] = new Group(code, given);
                        table = record.Type == "TABLE" && handle == 0 ? given : table;
                        _changed = true;
                    }

                    // The owner of a record of a table is its head; a reactor, between the 102 groups, is not it.
                    if (table != null && record.Type != "TABLE")
                    {
                        bool listed = false;

                        for (int i = 1; i < DataStart(record); i++)
                        {
                            Group group = record.Groups[i];

                            if (group.Code == 102)
                            {
                                listed = group.Value.StartsWith("{", StringComparison.Ordinal);
                            }
                            else if (group.Code == 330 && !listed)
                            {
                                record.Groups[i] = new Group(330, table);
                                break;
                            }
                        }
                    }
                }
            }

            // The links to what the drawing no longer holds taken out: an extension dictionary, and the data (ACDSDATA) kept of
            // a lost object. AutoCAD 2021 discards a file whose data names an object that is not there, and AUDITs one with
            // links to lost dictionaries with 130 errors. A reactor that names nothing is read with none, and stays.
            private void DropDangling()
            {
                var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (Record record in _from._sections.Where(s => s.Name != "HEADER").SelectMany(s => s.Records))
                {
                    if (HandleOf(record) is string handle)
                    {
                        held.Add(handle);
                    }
                }

                bool Lost(Group group) => group.Value.Trim() != "0" && !held.Contains(group.Value.Trim());

                // A table whose style is gone is given the standard one: AutoCAD 2021 faults on listing the entities of a
                // drawing with such a table.
                string tableStyle = StandardTableStyle();

                foreach (Section section in _from._sections.Where(s => s.Name != "HEADER" && s.Name != "CLASSES"))
                {
                    if (section.Name == "ACDSDATA")
                    {
                        _changed |=
                            section.Records.RemoveAll(r =>
                                r.Type == "ACDSRECORD" && r.Groups.Exists(g => g.Code == 320 && Lost(g))
                            ) > 0;
                        continue;
                    }

                    foreach (Record record in section.Records)
                    {
                        if (record.Type == "ACAD_TABLE" && tableStyle != null)
                        {
                            int style = record.Groups.FindIndex(g => g.Code == 342);

                            if (style >= 0 && Lost(record.Groups[style]))
                            {
                                record.Groups[style] = new Group(342, tableStyle);
                                _changed = true;
                            }
                        }

                        for (int i = 1; i < record.Groups.Count; i++)
                        {
                            Group open = record.Groups[i];

                            if (open.Code != 102 || open.Value != "{ACAD_XDICTIONARY")
                            {
                                continue;
                            }

                            int end = record.Groups.FindIndex(i + 1, g => g.Code == 102);

                            if (end < 0)
                            {
                                break;
                            }

                            for (int at = end - 1; at > i; at--)
                            {
                                if (Lost(record.Groups[at]))
                                {
                                    record.Groups.RemoveAt(at);
                                    _changed = true;
                                    end--;
                                }
                            }

                            if (end == i + 1)
                            {
                                record.Groups.RemoveRange(i, 2);
                                i--;
                            }
                        }
                    }
                }
            }

            // The handle of the table style Standard the root dictionary lists; null where it lists none.
            private string StandardTableStyle()
            {
                List<Record> objects = _from.Find("OBJECTS").Records;
                Record root = objects.Find(r => r.Type == "DICTIONARY");
                string listing =
                    root == null ? null : Entries(root).FirstOrDefault(e => e.Name == "ACAD_TABLESTYLE").Handle;
                Record styles = objects.Find(r => r.Type == "DICTIONARY" && Same(HandleOf(r), listing));
                return styles == null ? null : Entries(styles).FirstOrDefault(e => Same(e.Name, "Standard")).Handle;
            }

            // The handle each block record is named by where it is missing: the owner of its BLOCK, or of the layout of its
            // space, which the records pointing at it keep naming.
            private void Owners()
            {
                foreach (Record record in _from._sections.Where(s => s.Name != "HEADER").SelectMany(s => s.Records))
                {
                    if (HandleOf(record) is string own)
                    {
                        _taken.Add(own);
                    }
                }

                foreach (Record record in _from.Find("BLOCKS")?.Records ?? new List<Record>())
                {
                    if (record.Type == "BLOCK" && DxfVersionConverter.OwnerOf(record) is string owner)
                    {
                        _owners[NameOf(record)] = owner;
                    }
                }

                foreach (
                    Record layout in _from.Find("OBJECTS")?.Records.Where(r => r.Type == "LAYOUT") ?? new Record[0]
                )
                {
                    int marker = layout.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbLayout");

                    if (marker < 0)
                    {
                        continue;
                    }

                    Group owner = layout.Groups.Skip(marker).FirstOrDefault(g => g.Code == 330);
                    bool model = layout.Groups.Skip(marker).Any(g => g.Code == 1 && Same(g.Value, "Model"));
                    string space = model ? "*Model_Space" : "*Paper_Space";

                    if (owner.Value != null && !_owners.ContainsKey(space))
                    {
                        _owners.Add(space, owner.Value.Trim());
                    }
                }
            }

            private static HashSet<string> StyleHandles(Dictionary<string, List<Record>> tables) =>
                new HashSet<string>(
                    tables["STYLE"].Skip(1).Select(HandleOf).Where(h => h != null),
                    StringComparer.OrdinalIgnoreCase
                );

            // The handle of a block record put in.
            private string BlockHandle(string name) =>
                _owners.TryGetValue(name, out string owner) && _taken.Add(owner) ? owner : New();

            private Section Ensure(string name)
            {
                Section section = _from.Find(name);

                if (section != null)
                {
                    return section;
                }

                section = new Section(name);
                int rank = Array.IndexOf(SectionOrder, name);
                int at = _from._sections.FindIndex(s =>
                    Array.IndexOf(SectionOrder, s.Name) is int other && (other < 0 || other > rank)
                );
                _from._sections.Insert(at < 0 ? _from._sections.Count : at, section);
                _changed = true;
                return section;
            }

            private static Record Copy(Record record)
            {
                var made = new Record();
                made.Groups.AddRange(record.Groups);
                return made;
            }

            private static bool Marked(Record record) => record.Groups.Exists(g => g.Code == 100);

            // Gives a record the handle it lacks.
            private void Handled(Record record)
            {
                int code = HandleCode(record);

                if (HandleOf(record) == null && !record.Groups.Exists(g => g.Code == code))
                {
                    // A TABLE names itself first.
                    int at = record.Type == "TABLE" ? record.Groups.FindIndex(g => g.Code == 2) + 1 : 1;
                    record.Groups.Insert(Math.Max(1, at), new Group(code, New()));
                    _changed = true;
                }
            }

            // AutoCAD 2021 discards a file with the handle of a table before its name.
            private void NamedFirst(Record head)
            {
                int name = head.Groups.FindIndex(g => g.Code == 2);
                int handle = head.Groups.FindIndex(g => g.Code == HandleCode(head));

                if (handle >= 0 && handle < name)
                {
                    Group given = head.Groups[handle];
                    head.Groups.RemoveAt(handle);
                    head.Groups.Insert(name, given);
                    _changed = true;
                }
            }

            // Gives the head of a table without them the subclass markers of R13 on.
            private void MarkTable(Record head, string table)
            {
                if (!Marked(head))
                {
                    int at = head.Groups.FindIndex(g => g.Code == 70);
                    at = at < 0 ? head.Groups.Count : at;
                    head.Groups.Insert(at, new Group(100, "AcDbSymbolTable"));

                    if (table == "DIMSTYLE" && _to._target >= 1015)
                    {
                        int count = head.Groups.FindIndex(g => g.Code == 70);
                        head.Groups.Insert(count + 1, new Group(100, "AcDbDimStyleTable"));
                        head.Groups.Insert(count + 2, new Group(71, "0"));
                    }

                    _changed = true;
                }
            }

            // Puts a group into a record before its extended data.
            private void Append(Record record, int code, string value)
            {
                // A dictionary of thousands of entries is not looked through for where its extended data begins at each one.
                int end = record.Groups.Count;
                record.Groups.Insert(
                    record.Groups[end - 1].Code < 1000 ? end : DataStart(record),
                    new Group(code, value)
                );
                _changed = true;
            }

            private static string NameOf(Record record) =>
                DxfReader.NameOf(DxfVersionConverter.Name(record) ?? string.Empty);

            private static Record Named(List<Record> records, string name) =>
                records.Find(r => r.Type != "TABLE" && Same(NameOf(r), name));

            private static string HandleOfName(List<Record> records, string name) => HandleOf(Named(records, name));

            private Record Skeleton(string table, string name) =>
                _to.Find("TABLES").Records.Find(r => r.Type == table && Same(NameOf(r), name));

            // The objects: the empty drawing's where there is no named object dictionary, else its plot style where the
            // dictionary has none. What was put in is given back, to be linked to the block records.
            private List<Record> Objects()
            {
                List<Record> skeleton = _to.Find("OBJECTS").Records;
                Section section = Ensure("OBJECTS");
                Record plot = skeleton.Find(r => r.Type == "ACDBPLACEHOLDER");
                var made = new List<Record>();
                Record root = section.Records.Find(r => r.Type == "DICTIONARY");

                // The named object dictionary is owned by nothing and stands first: a first dictionary something owns is one it
                // named, and it itself may stand further on, else it was lost.
                if (root != null && DxfVersionConverter.OwnerOf(root) is string above && above != "0")
                {
                    root = section.Records.Find(r => r.Type == "DICTIONARY" && DxfVersionConverter.OwnerOf(r) == "0");

                    if (root != null)
                    {
                        section.Records.Remove(root);
                        section.Records.Insert(0, root);
                        _changed = true;
                    }
                }

                string placeholder = plot == null ? null : HandleOf(plot);

                if (root == null)
                {
                    made.AddRange(skeleton.Select(Copy));
                    section.Records.InsertRange(0, made);
                    _changed = true;
                    _plotStyle = placeholder;
                    return made;
                }

                // A dictionary of AutoCAD's own that the root names and is not there is taken out, and what it listed is taken
                // in again. Any other entry is the drawing's own.
                var there = new HashSet<string>(
                    section.Records.Select(HandleOf).Where(h => h != null),
                    StringComparer.OrdinalIgnoreCase
                );

                foreach ((string name, string handle) in Entries(root).ToList())
                {
                    if (there.Contains(handle) || !Array.Exists(Listed, l => l.Key == name))
                    {
                        continue;
                    }

                    int at = root.Groups.FindIndex(g => (g.Code == 350 || g.Code == 360) && g.Value.Trim() == handle);
                    root.Groups.RemoveRange(at - 1, 2);
                    _repaired = root;
                    _changed = true;
                }

                Record held = section.Records.Find(r => r.Type == "ACDBPLACEHOLDER" && HandleOf(r) != null);
                _plotStyle = held == null ? null : HandleOf(held);

                if (plot != null && !root.Groups.Exists(g => g.Code == 3 && g.Value == "ACAD_PLOTSTYLENAME"))
                {
                    Handled(root);
                    Record styles = Copy(skeleton.Find(r => r.Type == "ACDBDICTIONARYWDFLT"));
                    Record normal = Copy(skeleton.Find(r => r.Type == "ACDBPLACEHOLDER"));
                    string owner = HandleOf(root);

                    for (int i = 1; i < styles.Groups.Count; i++)
                    {
                        if (styles.Groups[i].Code == 330)
                        {
                            styles.Groups[i] = new Group(330, owner);
                        }
                    }

                    Append(root, 3, "ACAD_PLOTSTYLENAME");
                    Append(root, 350, HandleOf(styles));
                    section.Records.Add(styles);
                    section.Records.Add(normal);
                    _plotStyle = placeholder;
                }

                return made;
            }

            // The objects a dictionary of the root held and names no more, by their types: the key of the dictionary, and the
            // group an object names itself in. A group has no name of its own.
            private static readonly (string Type, string Key, int Name)[] Listed =
            {
                ("LAYOUT", "ACAD_LAYOUT", 1),
                ("GROUP", "ACAD_GROUP", 0),
                ("MATERIAL", "ACAD_MATERIAL", 1),
                ("MLEADERSTYLE", "ACAD_MLEADERSTYLE", 3),
                ("MLINESTYLE", "ACAD_MLINESTYLE", 2),
                ("PLOTSETTINGS", "ACAD_PLOTSETTINGS", 1),
                ("SCALE", "ACAD_SCALELIST", 300),
                ("TABLESTYLE", "ACAD_TABLESTYLE", 3),
                ("VISUALSTYLE", "ACAD_VISUALSTYLE", 2),
            };

            // A named object dictionary put in takes in what the lost one held, so that a drawing keeps its layouts with their
            // page setups and its styles: each object under the name the dictionary that held it gives it where that one is
            // left, else under its own. A layout of the empty drawing goes where one of the drawing has its name or its block.
            private void TakeIn(List<Record> made, string skeletonModel, string skeletonPaper)
            {
                Record root = made.Find(r => r.Type == "DICTIONARY") ?? _repaired;

                if (root == null)
                {
                    return;
                }

                List<Record> objects = _from.Find("OBJECTS").Records;
                var left = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

                foreach (Record record in objects)
                {
                    if (record.Type == "DICTIONARY" && !made.Contains(record) && HandleOf(record) is string own)
                    {
                        left[own] = record;
                    }
                }

                // Whether nothing of the drawing has the handle that owns a record.
                bool Unowned(Record record) =>
                    DxfVersionConverter.OwnerOf(record) is string owner && owner != "0" && !_taken.Contains(owner);

                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (Record dictionary in objects.Where(r => r.Type == "DICTIONARY" && !made.Contains(r)))
                {
                    if (!Unowned(dictionary))
                    {
                        continue;
                    }

                    foreach ((string name, string handle) in Entries(dictionary))
                    {
                        names[handle] = name;
                    }
                }

                var takenIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int anonymous = 0;

                foreach ((string type, string key, int code) in Listed)
                {
                    List<Record> lost = objects
                        .Where(r =>
                            r.Type == type
                            && !made.Contains(r)
                            && HandleOf(r) != null
                            && (
                                Unowned(r)
                                || (
                                    DxfVersionConverter.OwnerOf(r) is string holder
                                    && left.TryGetValue(holder, out Record held)
                                    && Unowned(held)
                                )
                            )
                        )
                        .ToList();

                    if (lost.Count == 0)
                    {
                        continue;
                    }

                    Record list = Listing(made, root, key);
                    string owner = HandleOf(list);
                    var used = new HashSet<string>(
                        Entries(list).Select(entry => entry.Name),
                        StringComparer.OrdinalIgnoreCase
                    );

                    foreach (Record record in lost)
                    {
                        string handle = HandleOf(record);

                        if (!names.TryGetValue(handle, out string name) || name.Length == 0)
                        {
                            name = OwnName(record, type, code);
                        }

                        if (type == "LAYOUT")
                        {
                            used.Remove(
                                DropLayout(made, list, name, BlockOfLayout(record), skeletonModel, skeletonPaper)
                                    ?? string.Empty
                            );
                        }

                        while (string.IsNullOrEmpty(name) || !used.Add(name))
                        {
                            name = "*A" + (++anonymous).ToString(CultureInfo.InvariantCulture);
                        }

                        Append(list, 3, name);
                        Append(list, 350, handle);
                        Reown(record, DxfVersionConverter.OwnerOf(record), owner);
                        takenIn.Add(handle);
                    }
                }

                // A dictionary left, all of whose entries the new ones hold, names nothing any more.
                objects.RemoveAll(r =>
                    r.Type == "DICTIONARY"
                    && !made.Contains(r)
                    && Unowned(r)
                    && Entries(r).Any()
                    && Entries(r).All(entry => takenIn.Contains(entry.Handle))
                );
            }

            // The names and handles a dictionary lists.
            private static IEnumerable<(string Name, string Handle)> Entries(Record dictionary)
            {
                string name = null;

                foreach (Group group in dictionary.Groups.Take(DataStart(dictionary)))
                {
                    if (group.Code == 3)
                    {
                        name = group.Value;
                    }
                    else if ((group.Code == 350 || group.Code == 360) && name != null)
                    {
                        yield return (name, group.Value.Trim());
                        name = null;
                    }
                }
            }

            // The dictionary the root lists under a key, put in empty where it lists none.
            private Record Listing(List<Record> made, Record root, string key)
            {
                string held = Entries(root).FirstOrDefault(entry => entry.Name == key).Handle;

                if (held != null)
                {
                    return _from.Find("OBJECTS").Records.Find(r => Same(HandleOf(r), held));
                }

                var list = new Record();
                list.Groups.Add(new Group(0, "DICTIONARY"));
                list.Groups.Add(new Group(5, New()));
                list.Groups.Add(new Group(330, HandleOf(root)));
                list.Groups.Add(new Group(100, "AcDbDictionary"));
                list.Groups.Add(new Group(281, "1"));
                Append(root, 3, key);
                Append(root, 350, HandleOf(list));
                made.Add(list);
                _from.Find("OBJECTS").Records.Add(list);
                return list;
            }

            // The name an object gives itself; of a layout, the one after its own marker, its page setup's being before.
            private static string OwnName(Record record, string type, int code)
            {
                int from =
                    type == "LAYOUT" ? record.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbLayout") : 0;

                if (code == 0 || from < 0)
                {
                    return null;
                }

                return record.Groups.Skip(from).FirstOrDefault(g => g.Code == code).Value;
            }

            // The handle of the block record whose space a layout shows.
            private static string BlockOfLayout(Record layout)
            {
                int from = layout.Groups.FindIndex(g => g.Code == 100 && g.Value == "AcDbLayout");
                return from < 0 ? null : layout.Groups.Skip(from).FirstOrDefault(g => g.Code == 330).Value?.Trim();
            }

            // Takes out the layout of the empty drawing that one of the drawing stands for; the name it was listed by, or null.
            private string DropLayout(
                List<Record> made,
                Record list,
                string name,
                string block,
                string skeletonModel,
                string skeletonPaper
            )
            {
                Record layout = made.Find(r =>
                    r.Type == "LAYOUT"
                    && (
                        Same(OwnName(r, "LAYOUT", 1), name)
                        || (BlockOfLayout(r) == skeletonModel && Same(block, _modelRecord))
                        || (BlockOfLayout(r) == skeletonPaper && Same(block, _paperRecord))
                    )
                );

                if (layout == null)
                {
                    return null;
                }

                int at = list.Groups.FindIndex(g => g.Code == 350 && g.Value == HandleOf(layout));
                string listed = null;

                if (at > 0)
                {
                    listed = list.Groups[at - 1].Value;
                    list.Groups.RemoveRange(at - 1, 2);
                }

                made.Remove(layout);
                _from.Find("OBJECTS").Records.Remove(layout);
                return listed;
            }

            // Names the new owner where a record named the one it had, as its owner and its reactor.
            private static void Reown(Record record, string from, string to)
            {
                for (int i = 1; i < record.Groups.Count && record.Groups[i].Code != 100; i++)
                {
                    if (record.Groups[i].Code == 330 && Same(record.Groups[i].Value.Trim(), from))
                    {
                        record.Groups[i] = new Group(330, to);
                    }
                }
            }

            // Every table, with its records, each with a handle and its subclass markers, the records AutoCAD makes in a new
            // drawing put in where there is none of the name. The records of each are the TABLE and what it holds.
            private Dictionary<string, List<Record>> CompletedTables()
            {
                var tables = new Dictionary<string, List<Record>>(StringComparer.OrdinalIgnoreCase);
                List<Record> current = null;

                foreach (Record record in Ensure("TABLES").Records)
                {
                    if (record.Type == "TABLE")
                    {
                        current = new List<Record> { record };
                        string name = DxfVersionConverter.Name(record) ?? string.Empty;

                        if (!tables.ContainsKey(name))
                        {
                            tables.Add(name, current);
                        }
                    }
                    else if (record.Type == "ENDTAB")
                    {
                        current = null;
                    }
                    else
                    {
                        current?.Add(record);
                    }
                }

                foreach ((string table, string[] names) in Completed)
                {
                    if (!tables.TryGetValue(table, out List<Record> records))
                    {
                        Record made = _to.Find("TABLES")
                            .Records.Find(r => r.Type == "TABLE" && Same(DxfVersionConverter.Name(r), table));
                        records = new List<Record> { Copy(made) };
                        tables.Add(table, records);
                        _changed = true;
                    }

                    Handled(records[0]);
                    NamedFirst(records[0]);
                    MarkTable(records[0], table);
                }

                _standardStyle = null;

                foreach ((string table, string[] names) in Completed)
                {
                    List<Record> records = tables[table];
                    string owner = HandleOf(records[0]);

                    for (int i = 1; i < records.Count; i++)
                    {
                        Record record = records[i];

                        if (!Marked(record))
                        {
                            if (table == "BLOCK_RECORD")
                            {
                                string layout = First(record, 340) ?? "0";
                                records[i] = BlockRecord(
                                    Skeleton(table, "*Model_Space"),
                                    NameOf(record),
                                    HandleOf(record) ?? BlockHandle(NameOf(record)),
                                    owner
                                );
                                Set(records[i], 340, layout);
                            }
                            else
                            {
                                var converted = new List<Record>(1);
                                Rows(
                                    table,
                                    new List<Record> { record },
                                    owner,
                                    new Dictionary<string, Record>(),
                                    converted
                                );
                                records[i] = converted[0];
                            }

                            _changed = true;
                        }

                        // A block record is named by what points at it where it can be.
                        if (table == "BLOCK_RECORD" && HandleOf(records[i]) == null)
                        {
                            records[i].Groups.Insert(1, new Group(5, BlockHandle(NameOf(records[i]))));
                            _changed = true;
                        }

                        Handled(records[i]);

                        // A dimension style names its text style, Standard's where that handle is no style's.
                        if (table == "DIMSTYLE" && !StyleHandles(tables).Contains(First(records[i], 340) ?? "0"))
                        {
                            if (records[i].Groups.Exists(g => g.Code == 340))
                            {
                                Set(records[i], 340, _standardStyle);
                                _changed = true;
                            }
                        }
                    }

                    foreach (string name in names)
                    {
                        if (Named(records, name) == null)
                        {
                            Record record = Copy(Skeleton(table, name));
                            Set(record, 330, owner);

                            if (table == "DIMSTYLE")
                            {
                                Set(record, 340, _standardStyle);
                            }
                            else if (table == "LAYER")
                            {
                                Set(record, 390, _plotStyle);
                            }

                            if (table == "BLOCK_RECORD")
                            {
                                Set(record, 5, BlockHandle(name));
                            }

                            // AutoCAD 2021 wants the layer 0 first.
                            records.Insert(table == "LAYER" ? 1 : records.Count, record);
                            _changed = true;
                        }
                    }

                    if (table == "STYLE")
                    {
                        _standardStyle = HandleOfName(records, "Standard");
                    }
                }

                // R2000 brought the plot style of a layer.
                if (_to._target >= 1015)
                {
                    var placeholders = new HashSet<string>(
                        _from.Find("OBJECTS").Records.Where(r => r.Type == "ACDBPLACEHOLDER").Select(HandleOf),
                        StringComparer.OrdinalIgnoreCase
                    );

                    foreach (Record layer in tables["LAYER"].Skip(1))
                    {
                        string style = First(layer, 390)?.Trim();

                        if (style == null)
                        {
                            _plotStyle = _plotStyle ?? PlotStyle();
                            Append(layer, 390, _plotStyle);
                        }
                        else if (_plotStyle != null && !placeholders.Contains(style))
                        {
                            // It names a plot style the drawing no longer has.
                            Set(layer, 390, _plotStyle);
                            _changed = true;
                        }
                    }
                }

                return tables;
            }

            // A plot style for a dictionary that names none of its own.
            private string PlotStyle()
            {
                Record normal = Copy(_to.Find("OBJECTS").Records.Find(r => r.Type == "ACDBPLACEHOLDER"));
                _from.Find("OBJECTS").Records.Add(normal);
                _changed = true;
                return HandleOf(normal);
            }

            // The layers, linetypes, text and dimension styles and applications the records name and no table holds, added.
            private void Referenced(Dictionary<string, List<Record>> tables)
            {
                var named = new Dictionary<string, List<string>>(StringComparer.Ordinal);

                foreach (string table in new[] { "APPID", "LTYPE", "STYLE", "LAYER", "DIMSTYLE" })
                {
                    named[table] = new List<string>();
                }

                IEnumerable<Record> records = _from
                    ._sections.Where(s => s.Name == "BLOCKS" || s.Name == "ENTITIES" || s.Name == "OBJECTS")
                    .SelectMany(s => s.Records)
                    .Concat(tables.Values.SelectMany(t => t));

                TrimRecords(tables);

                // The names each table has a record of: a record that is there is the file's own, and so is what names it.
                foreach (string table in new[] { "APPID", "LTYPE", "STYLE", "LAYER", "DIMSTYLE" })
                {
                    _names[table] = new HashSet<string>(
                        tables[table].Skip(1).Select(NameOf),
                        StringComparer.OrdinalIgnoreCase
                    );
                }

                foreach (Record record in records)
                {
                    int data = DataStart(record);
                    string type = record.Type;
                    bool entity = record.Groups.Exists(g => g.Code == 8);

                    for (int i = 1; i < record.Groups.Count; i++)
                    {
                        Group group = record.Groups[i];
                        string table = null;
                        string instead = null;

                        switch (group.Code)
                        {
                            case 1001:
                                table = "APPID";
                                break;
                            case 1003:
                                table = "LAYER";
                                instead = "0";
                                break;
                            case 8 when i < data && type != "VPORT":
                                table = "LAYER";
                                instead = "0";
                                break;
                            case 6 when i < data && (entity || type == "LAYER"):
                                table = "LTYPE";
                                instead = type == "LAYER" ? "Continuous" : "ByLayer";
                                break;
                            case 7
                                when i < data
                                    && (type == "TEXT" || type == "ATTRIB" || type == "ATTDEF" || type == "MTEXT"):
                                table = "STYLE";
                                instead = "Standard";
                                break;
                            case 3 when i < data && (type == "DIMENSION" || type == "LEADER" || type == "TOLERANCE"):
                                table = "DIMSTYLE";
                                instead = "Standard";
                                break;
                        }

                        if (table == null)
                        {
                            continue;
                        }

                        if (HasRecord(_names[table], group.Value) || !RefusedName(table, group.Value))
                        {
                            named[table].Add(group.Value);
                            continue;
                        }

                        _changed = true;

                        // A name refused for the spaces at its ends is the name without them.
                        string cut = group.Value.Trim(' ');

                        if (cut.Length > 0 && !RefusedName(table, cut))
                        {
                            record.Groups[i] = new Group(group.Code, cut);
                            named[table].Add(cut);
                            continue;
                        }

                        if (instead != null)
                        {
                            record.Groups[i] = new Group(group.Code, instead);
                            named[table].Add(instead);
                            continue;
                        }

                        // The data of an application AutoCAD does not take the name of goes with it.
                        do
                        {
                            record.Groups.RemoveAt(i);
                        } while (
                            i < record.Groups.Count && record.Groups[i].Code >= 1000 && record.Groups[i].Code != 1001
                        );

                        i--;
                    }
                }

                foreach (string table in new[] { "APPID", "LTYPE", "STYLE", "LAYER", "DIMSTYLE" })
                {
                    List<Record> held = tables[table];
                    HashSet<string> names = _names[table];
                    string owner = HandleOf(held[0]);

                    foreach (string name in named[table])
                    {
                        string plain = DxfReader.NameOf(name);

                        if (
                            plain.Length == 0
                            || (table == "LTYPE" && (Same(plain, "ByLayer") || Same(plain, "ByBlock")))
                            || plain.IndexOf('|') >= 0
                            || !names.Add(plain)
                        )
                        {
                            continue;
                        }

                        if (table == "DIMSTYLE")
                        {
                            Record made = Copy(Named(held, "Standard"));
                            Set(made, 105, New());
                            Set(made, 2, name);
                            held.Add(made);
                        }
                        else
                        {
                            var row = new Record();
                            row.Groups.Add(new Group(0, table));
                            row.Groups.Add(new Group(2, name));
                            row.Groups.AddRange(NewRow(table));
                            _plotStyle =
                                table == "LAYER" && _to._target >= 1015 ? _plotStyle ?? PlotStyle() : _plotStyle;
                            var converted = new List<Record>(1);
                            Rows(table, new List<Record> { row }, owner, new Dictionary<string, Record>(), converted);
                            held.Add(converted[0]);
                        }

                        _changed = true;
                    }
                }
            }

            // A record whose name has spaces at its ends is given the name without them, where no other record has it.
            private void TrimRecords(Dictionary<string, List<Record>> tables)
            {
                foreach (string table in new[] { "APPID", "LTYPE", "STYLE", "LAYER", "DIMSTYLE" })
                {
                    var held = new HashSet<string>(
                        tables[table].Skip(1).Select(r => DxfVersionConverter.Name(r) ?? string.Empty),
                        StringComparer.OrdinalIgnoreCase
                    );

                    foreach (Record record in tables[table].Skip(1))
                    {
                        string name = DxfVersionConverter.Name(record) ?? string.Empty;
                        string cut = name.Trim(' ');

                        if (cut.Length > 0 && cut.Length != name.Length && !RefusedName(table, cut) && held.Add(cut))
                        {
                            Set(record, 2, cut);
                            _changed = true;
                        }
                    }
                }
            }

            // A BLOCK and ENDBLK for each space and each block record, a block record for each block, and what the blocks
            // hold completed.
            private void Blocks(Dictionary<string, List<Record>> tables)
            {
                Section section = Ensure("BLOCKS");
                List<Record> records = tables["BLOCK_RECORD"];
                string owner = HandleOf(records[0]);
                var made = new List<Record>(section.Records.Count);
                var content = new List<Record>();
                var defined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Record head = null;
                string block = null;
                bool paper = false;

                // The block record of each name, the first of one given twice: a drawing may hold tens of thousands.
                var named = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

                foreach (Record record in records.Where(r => r.Type != "TABLE"))
                {
                    string name = NameOf(record);

                    if (!named.ContainsKey(name))
                    {
                        named.Add(name, record);
                    }
                }

                foreach (Record source in section.Records)
                {
                    if (source.Type == "BLOCK")
                    {
                        string name = NameOf(source);

                        if (!named.TryGetValue(name, out Record holder))
                        {
                            Record record = BlockRecord(
                                Skeleton("BLOCK_RECORD", "*Model_Space"),
                                name,
                                BlockHandle(name),
                                owner
                            );
                            Set(record, 340, "0");
                            records.Add(record);
                            named.Add(name, record);
                            holder = record;
                            _changed = true;
                        }

                        defined.Add(name);
                        block = HandleOf(holder);
                        paper = IsSpace(name, "PAPER_SPACE");
                        _blocks[name] = block;
                        head = source;
                        content.Clear();

                        if (Marked(source))
                        {
                            Handled(source);
                            made.Add(source);
                        }
                        else
                        {
                            made.Add(BlockHead(source, block));
                            _changed = true;
                        }
                    }
                    else if (source.Type == "ENDBLK" && head != null)
                    {
                        Complete(content, block, paper);
                        made.AddRange(content);

                        if (Marked(source))
                        {
                            Handled(source);
                            made.Add(source);
                        }
                        else
                        {
                            made.Add(BlockEnd(source, head, block));
                            _changed = true;
                        }

                        head = null;
                    }
                    else if (head != null)
                    {
                        content.Add(source);
                    }
                    else
                    {
                        made.Add(source);
                    }
                }

                if (head != null)
                {
                    Complete(content, block, paper);
                    made.AddRange(content);
                    made.Add(BlockEnd(Unended(head), head, block));
                    _changed = true;
                }

                foreach (Record record in records.Skip(1))
                {
                    string name = NameOf(record);

                    if (name.Length == 0 || !defined.Add(name))
                    {
                        continue;
                    }

                    bool sheet = IsSpace(name, "PAPER_SPACE");
                    List<Record> blocks = _to.Find("BLOCKS").Records;
                    int at = blocks.FindIndex(r =>
                        r.Type == "BLOCK" && Same(NameOf(r), sheet ? "*Paper_Space" : "*Model_Space")
                    );
                    Record begin = Copy(blocks[at]);
                    Record end = Copy(blocks[at + 1]);
                    string handle = HandleOf(record);
                    Set(begin, 330, handle);
                    Set(end, 330, handle);

                    // A block of the name that is not a space, made from the empty drawing's model space.
                    if (!IsSpace(name, "MODEL_SPACE") && !sheet)
                    {
                        Set(begin, 5, New());
                        Set(end, 5, New());
                        Rename(begin, DxfVersionConverter.Name(record));
                    }

                    made.Add(begin);
                    made.Add(end);
                    _blocks[name] = handle;
                    _changed = true;
                }

                section.Records.Clear();
                section.Records.AddRange(made);
            }

            // Gives each entity of a block or of ENTITIES its handle, and one without subclass markers, with what follows it,
            // the form of R13 on, as a drawing of R12 is given it.
            private void Complete(List<Record> entities, string owner, bool paper)
            {
                var made = new List<Record>(entities.Count);

                for (int i = 0; i < entities.Count; i++)
                {
                    Record head = entities[i];
                    int end = i + 1;

                    if (head.Type == "POLYLINE" || (head.Type == "INSERT" && Whole(head, 66) == 1))
                    {
                        while (
                            end < entities.Count && (entities[end].Type == "VERTEX" || entities[end].Type == "ATTRIB")
                        )
                        {
                            end++;
                        }

                        if (end < entities.Count && entities[end].Type == "SEQEND")
                        {
                            end++;
                        }
                    }

                    List<Record> group = entities.GetRange(i, end - i);
                    i = end - 1;

                    if (!Marked(head))
                    {
                        var converted = new List<Record>(group.Count);

                        try
                        {
                            Entities(group, owner, paper, converted);
                            made.AddRange(converted);
                            _changed = true;
                            continue;
                        }
                        catch (NotSupportedException)
                        {
                            // A kind R12 has not, without its markers: what it is to hold is not known, so it stays.
                        }
                    }

                    foreach (Record record in group)
                    {
                        Handled(record);
                        made.Add(record);
                    }
                }

                entities.Clear();
                entities.AddRange(made);
            }

            // The layouts put in are those of the block records of the spaces, and each space names its layout.
            private void Link(List<Record> objects, List<Record> records, string skeletonModel, string skeletonPaper)
            {
                foreach (Record record in objects)
                {
                    for (int i = 1; i < record.Groups.Count; i++)
                    {
                        Group group = record.Groups[i];

                        if (group.Code != 330)
                        {
                            continue;
                        }

                        if (group.Value == skeletonModel)
                        {
                            record.Groups[i] = new Group(330, _modelRecord);
                        }
                        else if (group.Value == skeletonPaper)
                        {
                            record.Groups[i] = new Group(330, _paperRecord);
                        }
                    }
                }

                var layouts = new HashSet<string>(
                    objects.Where(r => r.Type == "LAYOUT").Select(HandleOf),
                    StringComparer.OrdinalIgnoreCase
                );

                // A block record copied from the empty drawing names the empty drawing's layout.
                foreach (Record record in records.Skip(1))
                {
                    int at = record.Groups.FindIndex(g => g.Code == 340);
                    Record skeleton = Skeleton("BLOCK_RECORD", NameOf(record));
                    string layout = skeleton == null ? null : First(skeleton, 340);

                    if (layout == null || at < 0 || record.Groups[at].Value != layout || layouts.Contains(layout))
                    {
                        continue;
                    }

                    // The layout of the drawing that names this block record, where it has one.
                    string handle = HandleOf(record);
                    Record held = _from
                        .Find("OBJECTS")
                        .Records.Find(r =>
                            r.Type == "LAYOUT" && r.Groups.Skip(1).Any(g => g.Code == 330 && g.Value == handle)
                        );
                    record.Groups[at] = new Group(340, (held == null ? null : HandleOf(held)) ?? "0");
                }
            }

            // The tables back into their section, in their order, each with its count and its ENDTAB.
            private void Store(Dictionary<string, List<Record>> tables)
            {
                Section section = _from.Find("TABLES");
                var order = new List<string>();

                foreach (Record record in section.Records.Where(r => r.Type == "TABLE"))
                {
                    order.Add(DxfVersionConverter.Name(record) ?? string.Empty);
                }

                for (int i = 0; i < Completed.Length; i++)
                {
                    if (!order.Exists(n => Same(n, Completed[i].Table)))
                    {
                        int at = order.FindIndex(n => Array.FindIndex(Completed, c => Same(c.Table, n)) > i);
                        order.Insert(at < 0 ? order.Count : at, Completed[i].Table);
                    }
                }

                var records = new List<Record>(section.Records.Count);

                foreach (string name in order.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    List<Record> table = tables[name];
                    int count = table.Count - 1;

                    if (_changed)
                    {
                        string number = count.ToString(CultureInfo.InvariantCulture);
                        Set(table[0], 70, number);

                        if (Same(name, "DIMSTYLE"))
                        {
                            Set(table[0], 71, number);
                        }
                    }

                    records.AddRange(table);
                    var end = new Record();
                    end.Groups.Add(new Group(0, "ENDTAB"));
                    records.Add(end);
                }

                section.Records.Clear();
                section.Records.AddRange(records);
            }

            // What a record of a table made for a name is given, as AutoCAD gives one it makes.
            private static Group[] NewRow(string table)
            {
                switch (table)
                {
                    case "LTYPE":
                        return new[]
                        {
                            new Group(70, "0"),
                            new Group(3, string.Empty),
                            new Group(72, "65"),
                            new Group(73, "0"),
                            new Group(40, "0.0"),
                        };
                    case "LAYER":
                        return new[] { new Group(70, "0"), new Group(62, "7"), new Group(6, "Continuous") };
                    case "STYLE":
                        return new[]
                        {
                            new Group(70, "0"),
                            new Group(40, "0.0"),
                            new Group(41, "1.0"),
                            new Group(50, "0.0"),
                            new Group(71, "0"),
                            new Group(42, "2.5"),
                            new Group(3, "txt"),
                            new Group(4, string.Empty),
                        };
                    default:
                        return new[] { new Group(70, "0") };
                }
            }
        }
    }
}
