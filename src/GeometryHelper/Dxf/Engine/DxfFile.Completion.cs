using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GeometryHelper.Dxf
{
    // What AutoCAD 2021 refuses a drawing of R13 or later without, looked for before the drawing is saved.
    internal sealed partial class DxfFile
    {
        // The tables AutoCAD 2021 refuses a file without, each one of the nine, with the records it refuses it without.
        private static readonly (string Table, string[] Records)[] Demanded =
        {
            ("VPORT", new string[0]),
            ("LTYPE", new[] { "ByBlock", "ByLayer" }),
            ("LAYER", new[] { "0" }),
            ("STYLE", new string[0]),
            ("VIEW", new string[0]),
            ("UCS", new string[0]),
            ("APPID", new[] { "ACAD" }),
            ("DIMSTYLE", new string[0]),
            ("BLOCK_RECORD", new[] { "*Model_Space", "*Paper_Space" }),
        };

        /// <summary>Whether a record names an owner: a 330 other than 0, those of its reactors aside.</summary>
        private bool IsOwned(Rec record)
        {
            bool listed = false;

            foreach (Pair pair in PairsOf(record))
            {
                if (pair.Code == 100)
                {
                    break;
                }

                if (pair.Code == 102)
                {
                    listed = Text(record, pair).StartsWith("{", StringComparison.Ordinal);
                }
                else if (pair.Code == 330 && !listed)
                {
                    return Text(record, pair).Trim() != "0";
                }
            }

            return false;
        }

        /// <summary>
        /// What a file of R13 or later lacks that AutoCAD 2021 looks for: a section, one of the nine symbol tables, a record
        /// a table must have or that a record of the drawing names, the block of a space or of a block record, the root
        /// dictionary, the plot style of a layer, a handle or subclass marker of a record, or a <c>$HANDSEED</c> from which
        /// on no handle is taken. The file is not changed.
        /// </summary>
        internal AutoCadLacks LacksForAutoCad()
        {
            // A file that names no version and has no block records is read by AutoCAD as of R12, whatever its records
            // hold.
            if (
                _detached
                || !Style.Markers
                || (Version == null && TableItem("BLOCK_RECORD") == null && !HasSection("OBJECTS"))
            )
            {
                return AutoCadLacks.Nothing;
            }

            Flush();

            // AutoCAD opens a drawing of no entity and neither TABLES nor BLOCKS as it is.
            if (
                (Version != null && !Supports(1012))
                || (
                    !HasSection("TABLES")
                    && !HasSection("BLOCKS")
                    && HasSection("ENTITIES")
                    && !_sections.Any(section => section.Name == "ENTITIES" && Inside(section).Any())
                )
            )
            {
                return AutoCadLacks.Nothing;
            }

            if (
                Version == null
                || _walkedBare
                || _walkedClash
                || !HasSection("HEADER")
                || !HasSection("TABLES")
                || !HasSection("BLOCKS")
                || !HasSection("OBJECTS")
                || !(RootDictionary() is Rec root)
                || !_header.TryGetValue("$HANDSEED", out IReadOnlyList<DxfTypedValue> seed)
                || seed.Count == 0
                || !TryHex(seed[0].Value.Trim(), out ulong next)
            )
            {
                return AutoCadLacks.Refused;
            }

            // A handle at or past $HANDSEED may be one AutoCAD takes for itself.
            AutoCadLacks lacks =
                next == 0 || next > LastSeed || GreatestHandle() >= next ? AutoCadLacks.Seed : AutoCadLacks.Nothing;

            // R2000 brought the plot styles; AutoCAD opens a file without their dictionary, and AUDIT finds that of every
            // layer invalid.
            if (Supports(1015) && Entry(root, "ACAD_PLOTSTYLENAME") == null)
            {
                lacks |= AutoCadLacks.Tolerated;
            }

            // The named object dictionary is owned by nothing. A first dictionary something owns is one the lost one named:
            // AutoCAD opens the drawing and makes new layouts, their page setups lost.
            if (IsOwned(root))
            {
                lacks |= AutoCadLacks.Tolerated;
            }

            // AutoCAD crashes on a dictionary of layouts that is named and not there.
            if (Entry(root, "ACAD_LAYOUT") is string layouts && !HoldsObject(layouts))
            {
                return AutoCadLacks.Refused;
            }

            var names = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach ((string table, string[] records) in Demanded)
            {
                if (TableItem(table) == null)
                {
                    return AutoCadLacks.Refused;
                }

                var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                names.Add(table, held);

                foreach (Rec record in TableRecords(table))
                {
                    if (RefusedName(table, record) != null)
                    {
                        return AutoCadLacks.Refused;
                    }

                    DxfReader.Record read = Record(record);
                    held.Add(DxfReader.NameOf(read.Text(2) ?? string.Empty));

                    // R2000 brought the plot style of a layer.
                    if (table == "LAYER" && Supports(1015) && read.Text(390) == null)
                    {
                        return AutoCadLacks.Refused;
                    }
                }

                if (!records.All(held.Contains))
                {
                    return AutoCadLacks.Refused;
                }
            }

            var blocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Section section in _sections)
            {
                if (section.Name != "BLOCKS")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    if (record.Type == "BLOCK")
                    {
                        blocks.Add(DxfReader.NameOf(Record(record).Text(2) ?? string.Empty));
                    }
                }
            }

            if (
                !blocks.Contains("*Model_Space")
                || !blocks.Contains("*Paper_Space")
                || !blocks.SetEquals(names["BLOCK_RECORD"])
            )
            {
                return AutoCadLacks.Refused;
            }

            // A name with a record is the file's own, and is not judged: what a reference since bound or lost has left.
            // A table that ends in ~ is that of a name AutoCAD opens a file with, whatever it is: that of an MTEXT, a leader
            // or a tolerance.
            foreach ((string table, string word) in _walkedSuspects)
            {
                bool tolerated = table[table.Length - 1] == '~';
                string kind = tolerated ? table.Substring(0, table.Length - 1) : table;

                if (!DxfVersionConverter.HasRecord(names[kind], word) && DxfVersionConverter.RefusedName(kind, word))
                {
                    if (!tolerated)
                    {
                        return AutoCadLacks.Refused;
                    }

                    lacks |= AutoCadLacks.Tolerated;
                }
            }

            if (NamesStarLayerWithoutRecord(names["LAYER"]))
            {
                return AutoCadLacks.Refused;
            }

            // What AutoCAD makes itself, or reads without a record: the layer of an entity, ByLayer, ByBlock and Continuous,
            // the styles Standard. It opens a file, too, that lacks a record a name in ~ speaks of, or one of a layer of a
            // reference.
            foreach ((string table, string word) in _walkedNames)
            {
                bool tolerated = table[table.Length - 1] == '~';
                string kind = tolerated ? table.Substring(0, table.Length - 1) : table;
                string name = DxfReader.NameOf(word);
                tolerated |= kind == "LAYER" && name.IndexOf('|') >= 0;

                if (name.Length > 0 && !NeedsNoRecord(kind, name) && !names[kind].Contains(name))
                {
                    if (!tolerated)
                    {
                        return AutoCadLacks.Refused;
                    }

                    lacks |= AutoCadLacks.Tolerated;
                }
            }

            return lacks;
        }

        // AutoCAD 2021 makes the layer an entity names and has no record, but for one whose name begins with a *.
        private bool NamesStarLayerWithoutRecord(HashSet<string> layers)
        {
            foreach ((string table, string word) in _walkedSuspects)
            {
                if (
                    table == "LAYER"
                    && DxfReader.NameOf(word) is string name
                    && name.StartsWith("*", StringComparison.Ordinal)
                )
                {
                    if (!layers.Contains(name))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The records of a table whose names AutoCAD 2021 refuses a drawing of R13 or later for, each with its name as
        /// written: an ordinary space at either end, a control character, one of &lt; &gt; / \ " : ; ? * = , ` in it, a |
        /// in the name of a record of no external reference, or a * at the start of anything but a layer, the block of an
        /// anonymous block record or the viewport <c>*Active</c>. A layer <c>A&lt;B</c> is one; a layer <c>*W</c> and one
        /// whose name ends in a no-break space are not. A DXF writes a control character as <c>^</c> and a letter, so that
        /// <c>A^IB</c> is refused and <c>A^ B</c>, a caret, is not; for a DWG, which holds a caret as a letter, neither is.
        /// </summary>
        internal List<(Rec Record, string Name)> RefusedRecords(string table, bool forDwg = false)
        {
            var refused = new List<(Rec, string)>();

            foreach (Rec record in TableRecords(table))
            {
                if (RefusedName(table, record, forDwg) is string name)
                {
                    refused.Add((record, name));
                }
            }

            return refused;
        }

        /// <summary>
        /// Whether the table has a record that the library takes for the name given, as written, though it is written
        /// otherwise: <c>AB</c> beside <c>"AB "</c>.
        /// </summary>
        internal bool HasTwin(string table, string written)
        {
            string name = DxfReader.NameOf(written);
            return TableRecords(table)
                .Exists(record =>
                    WrittenName(record) is string other
                    && !string.Equals(other, written, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(DxfReader.NameOf(other), name, StringComparison.OrdinalIgnoreCase)
                );
        }

        // The name of a table's record as written, spaces at its ends with it; null where it has none.
        private string WrittenName(Rec record)
        {
            // Read to the name alone: a block's record holds lines of its preview after it.
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out int start, out int end))
            {
                if (code == 2)
                {
                    return Text(record, start, end).TrimEnd('\r', '\n');
                }
            }

            return null;
        }

        // The name of a table's record as written, where it is one AutoCAD 2021 refuses; null otherwise.
        private string RefusedName(string table, Rec record, bool forDwg = false)
        {
            string written = WrittenName(record);

            if (written == null || !MayBeRefused(written))
            {
                return null;
            }

            string name = DxfReader.Decode(written);

            // The names of anonymous blocks and of the current viewport begin with a *.
            if (table == "BLOCK_RECORD" && name.StartsWith("*", StringComparison.Ordinal))
            {
                name = name.Substring(1);
            }
            else if (table == "VPORT" && string.Equals(name, "*Active", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // What an external reference brought is XR|NAME, and flagged so (16); AutoCAD refuses a record of a | that
            // is not, a layer's too. The 70 of a block record is its insertion units, not flags, and AutoCAD refuses a |
            // in every one.
            int bar = name.IndexOf('|');
            bool dependent =
                table != "BLOCK_RECORD"
                && bar > 0
                && bar < name.Length - 1
                && int.TryParse(Record(record).Text(70), out int flags)
                && (flags & 16) != 0;

            // A | of the drawing's own AutoCAD 2021 opens in a DWG, its AUDIT naming it, and in a DXF it refuses the file, its
            // own too. Measured of a layer, linetype, text style and dimension style; none of the others can be given one.
            bool kept =
                dependent
                || (
                    forDwg
                    && bar > 0
                    && name[name.Length - 1] != '|'
                    && (table == "LAYER" || table == "LTYPE" || table == "STYLE" || table == "DIMSTYLE")
                );

            if (kept)
            {
                name = name.Replace("|", string.Empty);
            }

            bool refused =
                DxfVersionConverter.RefusedName(table, forDwg ? name.Replace('^', '_') : name)
                || name.IndexOf('|') >= 0;
            return refused ? written : null;

            // Most names hold nothing of what the rule speaks of.
            bool MayBeRefused(string name) =>
                name.Length > 0 && (name[0] == ' ' || name[name.Length - 1] == ' ' || name.IndexOfAny(Suspicious) >= 0);
        }

        private static readonly char[] Suspicious = Enumerable
            .Range(0, 32)
            .Select(i => (char)i)
            .Concat("<>/\\\":;?*=,`|^\u007f")
            .ToArray();

        /// <summary>The names the records of a table give.</summary>
        internal List<string> TableRecordNames(string table) =>
            TableRecords(table).Select(record => DxfReader.NameOf(Record(record).Text(2) ?? string.Empty)).ToList();

        /// <summary>
        /// Whether the file holds what AutoCAD 2021 discards it for and a DWG written of it would hold too: a handle given
        /// twice or a table of handle 0, a record of a refused name, or a layer <c>*W</c> an entity names and no record.
        /// </summary>
        internal bool LacksForDwg()
        {
            if (_detached || !Style.Markers || !HasSection("TABLES") || (Version != null && !Supports(1012)))
            {
                return false;
            }

            Flush();

            if (_walkedClash || Demanded.Any(table => RefusedRecords(table.Table, true).Count > 0))
            {
                return true;
            }

            var layers = new HashSet<string>(
                TableRecords("LAYER").Select(layer => DxfReader.NameOf(Record(layer).Text(2) ?? string.Empty)),
                StringComparer.OrdinalIgnoreCase
            );
            return NamesStarLayerWithoutRecord(layers);
        }

        /// <summary>
        /// Gives the later records of a handle given to more than one a new handle, and says so in <see cref="Warnings"/>:
        /// AutoCAD 2021 refuses such a drawing of R13 or later ("Bad handle 100: already in use"), and two entities of one
        /// handle are found as one. Of two lines of the handle 100 the first keeps it and the second gets the next handle free.
        /// What names the handle names the record that had it first, but what a later record owns follows it: its ATTRIB,
        /// VERTEX and SEQEND records, the entities of its block, and the records its hard owner handles (360, and 350 of a
        /// DICTIONARY) name whose owner (330) is the old handle. Where the records it owns were copied under the same handles
        /// too, as a line and its dictionary pasted as text, the second line takes the second dictionary. A file of R12 is left
        /// as it is.
        /// </summary>
        /// <returns>Whether any record was given a new handle.</returns>
        internal bool RenumberHandlesGivenTwice()
        {
            if (!_walkedClash || _detached || !Style.Markers || (Version != null && !Supports(1012)))
            {
                return false;
            }

            ForgetDrawOrders();
            var left = new List<string>();
            RemoveTableRecordsGivenAgain(left);
            var held = new Dictionary<ulong, int>();
            // The later records of a handle, by the handle and which of them each is, with what each owns.
            var later = new Dictionary<(ulong Handle, int Turn), (DxfRecovery.RecordEdit Edit, ulong Owner)>();
            var owns = new List<(ulong Handle, int Turn, ulong Target)>();
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            var edits = new List<DxfRecovery.RecordEdit>();
            var renamed = new List<string>();
            // What the records given a new handle own, to follow them: by the handle owned, and by the name of a block.
            var owned = new Dictionary<ulong, (ulong Old, string New)>();
            var blocks = new Dictionary<string, (ulong Old, string New)>(StringComparer.OrdinalIgnoreCase);
            var sequences = new Dictionary<(Section, int), (ulong Old, string New)>();
            var twice = new HashSet<ulong>();
            // A LAYOUT given again as it is, a second of its name: left out, as the records of tables are.
            var first = new Dictionary<ulong, Rec>();
            var again = new Dictionary<Section, HashSet<int>>();

            foreach (Section section in _sections)
            {
                ordinals.TryGetValue(section.Name, out int ordinal);
                ordinals[section.Name] = ordinal + 1;

                if (section.Name == "HEADER")
                {
                    continue;
                }

                int index = 0;

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;
                    int current = index++;
                    int code = record.Type == "DIMSTYLE" ? 105 : 5;

                    foreach (Pair pair in PairsOf(record))
                    {
                        if (pair.Code == 100)
                        {
                            break;
                        }

                        if (pair.Code != code)
                        {
                            continue;
                        }

                        // The handle 0 of a table's head is put right as the drawing is saved.
                        if (TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out ulong handle) && handle != 0)
                        {
                            held.TryGetValue(handle, out int turn);
                            held[handle] = turn + 1;

                            if (turn == 0)
                            {
                                first[handle] = record;
                                break;
                            }

                            if (record.Type == "LAYOUT" && SameAgain(first[handle], record))
                            {
                                if (!again.TryGetValue(section, out HashSet<int> places))
                                {
                                    again[section] = places = new HashSet<int>();
                                }

                                places.Add(current);
                                left.Add(record.Type + " " + handle.ToString("X", CultureInfo.InvariantCulture));
                                break;
                            }

                            twice.Add(handle);

                            var edit = new DxfRecovery.RecordEdit(section.Name, ordinal, current)
                            {
                                HandleCode = code,
                                NewHandle = NewHandle(),
                            };
                            edits.Add(edit);
                            later[(handle, turn)] = (edit, OwnerOf(record, out ulong owner) ? owner : 0);
                            (ulong, string) moved = (handle, edit.NewHandle);
                            sequences.Add((section, current), moved);

                            foreach (Pair one in PairsOf(record))
                            {
                                if (
                                    (one.Code == 360 || (one.Code == 350 && record.Type == "DICTIONARY"))
                                    && TryHex(record.Bytes, one.ValueStart, one.ValueEnd, out ulong target)
                                )
                                {
                                    owned[target] = moved;
                                    owns.Add((handle, turn, target));
                                }
                            }

                            if (record.Type == "BLOCK_RECORD")
                            {
                                blocks[DxfReader.NameOf(Record(record).Text(2) ?? string.Empty).Trim()] = moved;
                            }

                            renamed.Add(
                                record.Type
                                    + " "
                                    + handle.ToString("X", CultureInfo.InvariantCulture)
                                    + " is "
                                    + edit.NewHandle
                            );
                        }

                        break;
                    }

                    return false;
                });
            }

            if (edits.Count == 0 && left.Count == 0)
            {
                return false;
            }

            // A record and what it owns copied together: the later one takes the later copy.
            foreach ((ulong handle, int turn, ulong target) in owns)
            {
                if (later.TryGetValue((target, turn), out var copy) && copy.Owner == handle)
                {
                    DxfRecovery.RecordEdit owner = later[(handle, turn)].Edit;
                    (owner.Pointers ?? (owner.Pointers = new Dictionary<ulong, string>()))[target] =
                        copy.Edit.NewHandle;
                    copy.Edit.NewOwner = owner.NewHandle;
                    (copy.Edit.Pointers ?? (copy.Edit.Pointers = new Dictionary<ulong, string>()))[handle] =
                        owner.NewHandle;
                }
            }

            if (edits.Count > 0)
            {
                FollowOwners(edits, owned, blocks, sequences, twice);
                ApplyAuditRepairs(edits, 0, _nextHandle - 1);
            }

            foreach (KeyValuePair<Section, HashSet<int>> places in again)
            {
                int index = 0;

                VisitInside(places.Key, (Rec record, out Rec? now) =>
                {
                    now = null;
                    return places.Value.Contains(index++);
                });
            }

            string Listed(List<string> records) =>
                string.Join(", ", records.Take(5))
                + (records.Count > 5 ? " and " + Number(records.Count - 5) + " more" : string.Empty);
            string said =
                "A handle is given to more than one record, which AutoCAD refuses:"
                + (
                    renamed.Count > 0
                        ? " each later record was given a new one (" + Listed(renamed) + ")"
                        : string.Empty
                )
                + (renamed.Count > 0 && left.Count > 0 ? ";" : string.Empty)
                + (left.Count > 0 ? " a record given again as it is was left out (" + Listed(left) + ")" : string.Empty)
                + ".";
            Warnings = Warnings.Concat(new[] { said }).ToArray();
            GeometryHelperLog.Warn("DxfDatabase: " + said);
            return true;
        }

        // Takes out each record of a table written again as it is, under the same handle: a second of its name, which AutoCAD
        // 2021 audits a drawing with an error for, as the record of paper space given twice. Each is told in left.
        private void RemoveTableRecordsGivenAgain(List<string> left)
        {
            foreach (
                string table in new[]
                {
                    "BLOCK_RECORD",
                    "LAYER",
                    "LTYPE",
                    "STYLE",
                    "DIMSTYLE",
                    "UCS",
                    "VIEW",
                    "VPORT",
                    "APPID",
                }
            )
            {
                var met = new Dictionary<string, List<DxfTypedValue>>(StringComparer.OrdinalIgnoreCase);

                foreach (DxfItem item in TableItems(table).ToList())
                {
                    var groups = GroupsOf(item).ToList();
                    string handle = groups.FirstOrDefault(g => g.TypeCode == (table == "DIMSTYLE" ? 105 : 5)).Value;

                    if (handle == null)
                    {
                        continue;
                    }

                    if (!met.TryGetValue(handle, out List<DxfTypedValue> one))
                    {
                        met.Add(handle, groups);
                    }
                    else if (
                        one.Select(g => (g.TypeCode, g.Value)).SequenceEqual(groups.Select(g => (g.TypeCode, g.Value)))
                    )
                    {
                        RemoveTableRecord(item, table);
                        left.Add(table + " " + handle.Trim());
                    }
                }
            }
        }

        // Whether two records hold the same groups, one for one.
        private bool SameAgain(Rec one, Rec two) =>
            PairsOf(one)
                .Select(pair => (pair.Code, Text(one, pair).Trim()))
                .SequenceEqual(PairsOf(two).Select(pair => (pair.Code, Text(two, pair).Trim())));

        // The owner (330) of each record a record given a new handle owns, set to that handle (see
        // RenumberHandlesGivenTwice): a record of a handle given twice itself is left, as which one is owned is not known.
        private void FollowOwners(
            List<DxfRecovery.RecordEdit> edits,
            Dictionary<ulong, (ulong Old, string New)> owned,
            Dictionary<string, (ulong Old, string New)> blocks,
            Dictionary<(Section, int), (ulong Old, string New)> sequences,
            HashSet<ulong> twice
        )
        {
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            var given = edits.ToDictionary(e => (e.SectionName, e.SectionOrdinal, e.RecordIndex));

            foreach (Section section in _sections)
            {
                ordinals.TryGetValue(section.Name, out int ordinal);
                ordinals[section.Name] = ordinal + 1;

                if (section.Name == "HEADER")
                {
                    continue;
                }

                int index = 0;
                (ulong Old, string New)? sequence = null;
                (ulong Old, string New)? block = null;

                VisitInside(section, (Rec record, out Rec? now) =>
                {
                    now = null;
                    int current = index++;

                    if (record.Type != "ATTRIB" && record.Type != "VERTEX" && record.Type != "SEQEND")
                    {
                        sequence = sequences.TryGetValue((section, current), out var head)
                            ? head
                            : default((ulong, string)?);
                    }

                    if (record.Type == "BLOCK")
                    {
                        string name = DxfReader.NameOf(Record(record).Text(2) ?? string.Empty).Trim();
                        block = blocks.TryGetValue(name, out var found) ? found : default((ulong, string)?);
                    }

                    if (!OwnerOf(record, out ulong owner))
                    {
                        return false;
                    }

                    string moved =
                        sequence?.Old == owner ? sequence.Value.New
                        : block?.Old == owner ? block.Value.New
                        : HandleOf(record, out ulong own)
                        && !twice.Contains(own)
                        && owned.TryGetValue(own, out var by)
                        && by.Old == owner
                            ? by.New
                        : null;

                    if (moved != null)
                    {
                        if (!given.TryGetValue((section.Name, ordinal, current), out DxfRecovery.RecordEdit edit))
                        {
                            edits.Add(edit = new DxfRecovery.RecordEdit(section.Name, ordinal, current));
                        }

                        edit.NewOwner = moved;
                    }

                    return false;
                });
            }
        }

        // The owner a record names: its first 330 outside its groups of reactors and before its first subclass.
        private bool OwnerOf(Rec record, out ulong owner)
        {
            int depth = 0;

            foreach (Pair pair in PairsOf(record))
            {
                if (pair.Code == 100)
                {
                    break;
                }

                if (pair.Code == 102)
                {
                    depth = Text(record, pair).Trim().StartsWith("{", StringComparison.Ordinal) ? 1 : 0;
                }
                else if (pair.Code == 330 && depth == 0)
                {
                    return TryHex(record.Bytes, pair.ValueStart, pair.ValueEnd, out owner);
                }
            }

            owner = 0;
            return false;
        }

        /// <summary>
        /// The file with each block that a dimensional constraint's DIMENSION of an earlier block names written before that
        /// block, the order otherwise as it was; null where no DIMENSION does. AutoCAD 2021 discards a drawing ("Invalid Block
        /// Name: *D1") where a DIMENSION on the layer <c>*ADSK_CONSTRAINTS</c> names a block not yet read; one on another
        /// layer, and any other entity, may name a block written later.
        /// </summary>
        internal DxfFile ConstraintBlocksFirst()
        {
            Flush();

            if (!Sections("BLOCKS").Any(section => Inside(section).Any(NamesForConstraint)))
            {
                return null;
            }

            // The bytes of the file as it stands, read again, so that each record is at its own place in them.
            byte[] bytes;

            using (var saved = new MemoryStream(_length))
            {
                if (_slots == null)
                {
                    saved.Write(_bytes, 0, _length);
                }
                else
                {
                    WriteEdited(saved);
                }

                bytes = saved.ToArray();
            }

            DxfFile read = OpenText(bytes, bytes.Length);
            DxfFile moved = read.Reordered();
            DxfFile made = moved ?? read;

            // A file written before a representation had pictures of its own shares one, which AutoCAD 2021 refuses.
            return made.DropSharedConstraintPictures() || moved != null ? made : null;

            bool NamesForConstraint(Rec record) => ConstraintBlockOf(record) != null;
        }

        /// <summary>
        /// Whether a table, the content of one, a table style or a cell style map holds a true colour or the name of a colour of
        /// a book (420 to 437).
        /// </summary>
        internal bool HasTableColoursOfR2004() =>
            RecordsOfType(n => n == "BLOCKS" || n == "ENTITIES" || n == "OBJECTS", IsOfTable).Any(HasColourOrName);

        /// <summary>Whether a record of the type has the colours of a table's cells: the table, its content, a style.</summary>
        internal static bool IsOfTable(string type) =>
            type == "ACAD_TABLE" || type == "TABLECONTENT" || type == "TABLESTYLE" || type == "CELLSTYLEMAP";

        private static bool HasColourOrName(Rec record)
        {
            var walk = new GroupWalk(record);

            while (walk.Next(out int code, out _, out _))
            {
                if (code >= 420 && code <= 437)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether an action of an association, or an edge, a path or a point it works from, is in the form of R2013: an
        /// ACDBASSOCACTION or ACDBASSOCNETWORK at the version 2, or a parameter with the numbers R2013 adds
        /// (<see cref="DxfVersionConverter.ActionsOfBefore2013"/>).
        /// </summary>
        internal bool HasActionsOfR2013()
        {
            Flush();

            foreach (
                Rec record in RecordsOfType(
                    n => n == "OBJECTS",
                    t => t.StartsWith("ACDBASSOC", StringComparison.Ordinal)
                )
            )
            {
                if (record.Type == "ACDBASSOCACTION" || record.Type == "ACDBASSOCNETWORK")
                {
                    var groups = new List<DxfTypedValue>(Record(record).Groups());
                    int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value == "AcDbAssocAction") + 1;

                    if (at > 0 && at < groups.Count && groups[at].TypeCode == 90 && groups[at].Value.Trim() == "2")
                    {
                        return true;
                    }
                }
                else if (
                    DxfVersionConverter.IsActionParameter(record.Type)
                    && DxfVersionConverter.IsParameterOfR2013(record.Type, Record(record).Groups())
                )
                {
                    return true;
                }
            }

            return false;
        }

        // The block a record names where it is a DIMENSION of a dimensional constraint, else null.
        private string ConstraintBlockOf(Rec record)
        {
            if (record.Type != "DIMENSION" || !Is(LayerOf(record), "*ADSK_CONSTRAINTS"))
            {
                return null;
            }

            string named = Record(record).Text(2);
            return string.IsNullOrEmpty(named) ? null : DxfReader.NameOf(named);

            bool Is(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }

        // This file, unchanged since it was read, with the blocks moved; null where none has to be.
        private DxfFile Reordered()
        {
            var output = new MemoryStream(_length);
            bool moved = false;
            int from = 0;

            foreach (Section section in Sections("BLOCKS"))
            {
                // Where each block begins, its name, and which record follows the last.
                var starts = new List<int>();
                var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                for (int i = section.First + 1; i < section.Last; i++)
                {
                    if (_types[i] == "BLOCK")
                    {
                        string name = DxfReader.NameOf(Record(Original(i)).Text(2) ?? string.Empty);

                        if (!byName.ContainsKey(name))
                        {
                            byName.Add(name, starts.Count);
                        }

                        starts.Add(i);
                    }
                }

                if (starts.Count == 0)
                {
                    continue;
                }

                starts.Add(section.Last);
                var order = new List<int>();
                var placed = new bool[starts.Count - 1];
                var seen = new bool[placed.Length];

                for (int block = 0; block < placed.Length; block++)
                {
                    Place(block);
                }

                if (order.Select((block, at) => block != at).Any(other => other))
                {
                    moved = true;
                    output.Write(_bytes, from, _starts[starts[0]] - from);

                    foreach (int block in order)
                    {
                        output.Write(
                            _bytes,
                            _starts[starts[block]],
                            _starts[starts[block + 1]] - _starts[starts[block]]
                        );
                    }

                    from = _starts[section.Last];
                }

                // A block after those its constraints name that are not written yet, in the order of the file. The blocks waiting
                // are on a stack of its own, as a chain of ten thousand would run the thread out of its.
                void Place(int first)
                {
                    var waiting = new Stack<int>();
                    waiting.Push(first);

                    while (waiting.Count > 0)
                    {
                        int block = waiting.Peek();

                        if (seen[block])
                        {
                            waiting.Pop();

                            if (!placed[block])
                            {
                                placed[block] = true;
                                order.Add(block);
                            }

                            continue;
                        }

                        seen[block] = true;
                        var needed = new SortedSet<int>();

                        for (int i = starts[block]; i < starts[block + 1]; i++)
                        {
                            if (
                                ConstraintBlockOf(Original(i)) is string name
                                && byName.TryGetValue(name, out int other)
                                && !seen[other]
                            )
                            {
                                needed.Add(other);
                            }
                        }

                        foreach (int other in needed.Reverse())
                        {
                            waiting.Push(other);
                        }
                    }
                }
            }

            if (!moved)
            {
                return null;
            }

            output.Write(_bytes, from, _length - from);
            return OpenText(output.ToArray(), (int)output.Length);
        }

        private IEnumerable<Section> Sections(string name) => _sections.Where(section => section.Name == name);

        /// <summary>
        /// The greatest <c>$HANDSEED</c> that is kept: AutoCAD 2021 opens a drawing of FFFFFFFFFFFFFF00 and crashes on
        /// ones from FFFFFFFFFFFFFFFB on, having no handle left for what it makes.
        /// </summary>
        internal const ulong LastSeed = 0xFFFFFFFFFFFFFF00;

        // The greatest handle of a record that a seed can lie past: one so great that no seed follows it is passed over.
        private ulong GreatestHandle()
        {
            if (_walkedHandle < LastSeed)
            {
                return _walkedHandle;
            }

            ulong greatest = 0;

            foreach (Section section in _sections)
            {
                for (int i = section.First; section.Name != "HEADER" && i <= section.Last; i++)
                {
                    DxfReader.Record record = Record(Original(i));
                    string text = record.Type == "DIMSTYLE" ? record.Text(105) : record.Text(5);

                    if (text != null && TryHex(text.Trim(), out ulong handle) && handle > greatest && handle < LastSeed)
                    {
                        greatest = handle;
                    }
                }
            }

            return greatest;
        }

        /// <summary>
        /// The <c>$HANDSEED</c> of a file whose own is not past its handles: past the greatest handle of a record, that a
        /// group points to or that was given since.
        /// </summary>
        internal ulong SeedPastHandles()
        {
            ulong seed = GreatestHandle() + 1;

            if (_walkedPointed <= Dwg.DwgFileWriter.LastHandle)
            {
                seed = Math.Max(seed, _walkedPointed + 1);
            }

            ulong free = FirstFreeHandle();
            return free <= Dwg.DwgFileWriter.LastHandle ? Math.Max(seed, free) : seed;
        }

        // Whether a record of the OBJECTS section has the handle.
        private bool HoldsObject(string handle) =>
            _sections
                .Where(section => section.Name == "OBJECTS")
                .SelectMany(section => Inside(section))
                .Any(record =>
                    string.Equals(Record(record).Text(5)?.Trim(), handle, StringComparison.OrdinalIgnoreCase)
                );

        /// <summary>
        /// Whether the records of a file of R12 say that AutoCAD 2021 refuses it: a viewport without the view data of ACAD
        /// MVIEW, or extended data that names a layer the table of layers does not list.
        /// </summary>
        internal bool LacksForAutoCadInR12()
        {
            if (_walkedBareViewport)
            {
                return true;
            }

            var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0" };
            bool listed = false;

            foreach ((string table, string word) in _walkedNames)
            {
                if (table != "LAYER")
                {
                    continue;
                }

                if (!listed)
                {
                    listed = true;

                    foreach (Rec record in TableRecords("LAYER"))
                    {
                        layers.Add(DxfReader.NameOf(Record(record).Text(2) ?? string.Empty));
                    }
                }

                string name = DxfReader.NameOf(word);

                if (name.Length > 0 && !layers.Contains(name))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool NeedsNoRecord(string table, string name)
        {
            switch (table)
            {
                case "LTYPE":
                    return Is(name, "ByLayer") || Is(name, "ByBlock") || Is(name, "Continuous");
                case "STYLE":
                case "DIMSTYLE":
                    return Is(name, "Standard");
                default:
                    return false;
            }

            bool Is(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The version a file that names none is completed as, from what it holds, AutoCAD 2021 having been measured with
        /// the drawings of R2000 to R2018 without their HEADER: R2013 for the data section (ACDSDATA) R2013 brought; R2000
        /// where the classes have no count of their instances (91), which R2004 brought; R2004 for letters written as before
        /// R2007, <c>\U+</c> escapes or bytes of a code page that are not UTF-8; else R2010.
        /// </summary>
        internal int VersionOfWhatItHolds()
        {
            if (HasSection("ACDSDATA"))
            {
                return 1027;
            }

            List<Rec> classes = _sections
                .Where(section => section.Name == "CLASSES")
                .SelectMany(section => Inside(section))
                .Where(record => record.Type == "CLASS")
                .ToList();

            if (classes.Count > 0 && classes.TrueForAll(record => Record(record).Text(91) == null))
            {
                return 1015;
            }

            bool beyond = false;
            bool escaped = false;

            for (int i = 0; i < _length; i++)
            {
                beyond |= _bytes[i] >= 0x80;
                escaped |= _bytes[i] == '\\' && i + 2 < _length && _bytes[i + 1] == 'U' && _bytes[i + 2] == '+';
            }

            if (beyond)
            {
                try
                {
                    new UTF8Encoding(false, true).GetCharCount(_bytes, 0, _length);
                    return 1024;
                }
                catch (DecoderFallbackException)
                {
                    return 1018;
                }
            }

            return escaped ? 1018 : 1024;
        }

        /// <summary>The first handle no record of the file has and no group points to, at least <c>$HANDSEED</c>.</summary>
        internal ulong FirstFreeHandle()
        {
            KnowHandles();
            return _nextHandle;
        }
    }

    // How much AutoCAD 2021 minds what a file lacks.
    [Flags]
    internal enum AutoCadLacks
    {
        Nothing = 0,

        // It opens the file as it is.
        Tolerated = 1,

        // It may find a handle in use; $HANDSEED written past the handles mends that.
        Seed = 2,

        // It discards the file, or crashes.
        Refused = 4,
    }
}
