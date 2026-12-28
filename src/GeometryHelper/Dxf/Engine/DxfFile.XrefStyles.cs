using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// The records of the styles of external references made in the drawing, and their leaving out of what is written where
    /// nothing uses them.
    /// </content>
    internal sealed partial class DxfFile
    {
        /// <summary>
        /// The handles of the STYLE and DIMSTYLE records made of the styles of a reference, which are written only where
        /// something uses them; null where there is none. Never changed in place, for the steps of an undo list share it.
        /// </summary>
        internal HashSet<string> Unfiled { get; set; }

        internal bool IsUnfiled(DxfItem item) =>
            item != null && Unfiled != null && HandleOf(item) is string handle && Unfiled.Contains(handle);

        private int FlagsOfRecord(DxfItem item) =>
            int.TryParse(ValueOf(item, 70)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int flags)
                ? flags
                : 0;

        private string NameOfRecord(DxfItem item) => DxfReader.NameOf(ValueOf(item, 2) ?? string.Empty);

        /// <summary>The records of text styles and dimension styles flagged 16 whose names begin with a prefix.</summary>
        internal List<DxfItem> DependentStyles(string prefix)
        {
            var found = new List<DxfItem>();

            foreach (string table in new[] { "STYLE", "DIMSTYLE" })
            {
                foreach (DxfItem item in TableItems(table))
                {
                    if (
                        (FlagsOfRecord(item) & 16) != 0
                        && NameOfRecord(item).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        found.Add(item);
                    }
                }
            }

            return found;
        }

        /// <summary>Takes out the styles given that nothing uses, and flags the others 16 alone; whether any is changed.</summary>
        internal bool DropStyles(List<DxfItem> styles, bool write)
        {
            if (styles.Count == 0)
            {
                return false;
            }

            HashSet<DxfItem> used = UsedStyles();
            bool changes = false;

            foreach (DxfItem item in styles)
            {
                int flags = FlagsOfRecord(item);

                if (used.Contains(item))
                {
                    changes |= (flags & 32) != 0;

                    if (write && (flags & 32) != 0)
                    {
                        SetCommon(item, 70, (flags & ~32).ToString(CultureInfo.InvariantCulture));
                    }

                    continue;
                }

                changes = true;

                if (write)
                {
                    string table = item.Type;
                    string handle = HandleOf(item);
                    RemoveTableRecord(item, table);

                    if (table == "DIMSTYLE" && !(Unfiled?.Contains(handle) ?? false))
                    {
                        DxfDimStyleTable.ListHandle(this, handle, false);
                    }
                }
            }

            return changes;
        }

        /// <summary>
        /// The STYLE and DIMSTYLE records something uses: a dimension style by a dimension, leader or tolerance that names it; a
        /// text style by what names it (group 7), or points at it, a dimension style that is itself written among them.
        /// </summary>
        private HashSet<DxfItem> UsedStyles()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dimensionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var handles = new HashSet<ulong>();

            foreach (Section section in _sections)
            {
                bool objects = section.Name == "OBJECTS";

                if (!objects && section.Name != "ENTITIES" && section.Name != "BLOCKS")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    // A name of a record of a reference has a | in it, and a pointer at a style stands in a multileader, in the
                    // overrides of a dimension (DSTYLE) or in an object: the other records are not read group by group.
                    bool bar =
                        !objects
                        && Array.IndexOf(record.Bytes, (byte)'|', record.Start, record.End - record.Start) >= 0;

                    if (!objects && !bar && record.Type != "MULTILEADER" && !HoldsOverrides(record))
                    {
                        continue;
                    }

                    foreach (Pair pair in PairsOf(record))
                    {
                        if (pair.Code == 7 && DxfTextStyleTableRecord.NamesStyle(record.Type, 7))
                        {
                            names.Add(DxfReader.NameOf(Text(record, pair)));
                        }
                        else if (pair.Code == 3 && DxfDimStyleTableRecord.NamesDimStyle(record.Type, 3))
                        {
                            dimensionNames.Add(DxfReader.NameOf(Text(record, pair)));
                        }
                        else if (
                            (IsPointer(pair.Code) || pair.Code == 1005)
                            && TryHex(Text(record, pair).Trim(), out ulong at)
                        )
                        {
                            handles.Add(at);
                        }
                    }
                }
            }

            var used = new HashSet<DxfItem>();

            foreach (DxfItem item in TableItems("DIMSTYLE"))
            {
                bool named = dimensionNames.Contains(NameOfRecord(item));

                if (named)
                {
                    used.Add(item);
                }

                if ((named || !IsUnfiled(item)) && TryHex((ValueOf(item, 340) ?? string.Empty).Trim(), out ulong style))
                {
                    handles.Add(style);
                }
            }

            foreach (DxfItem item in TableItems("LTYPE"))
            {
                Rec record = RecordAt(item, 0);

                foreach (Pair pair in PairsOf(record))
                {
                    if (pair.Code == 340 && TryHex(Text(record, pair).Trim(), out ulong style))
                    {
                        handles.Add(style);
                    }
                }
            }

            foreach (DxfItem item in TableItems("STYLE"))
            {
                if (
                    names.Contains(NameOfRecord(item))
                    || TryHex(HandleOf(item) ?? string.Empty, out ulong own) && handles.Contains(own)
                )
                {
                    used.Add(item);
                }
            }

            return used;
        }

        private static readonly byte[] Overrides = { (byte)'D', (byte)'S', (byte)'T', (byte)'Y', (byte)'L', (byte)'E' };

        private static bool HoldsOverrides(Rec record)
        {
            int end = record.End - Overrides.Length;

            for (int i = record.Start; i <= end; i++)
            {
                i = Array.IndexOf(record.Bytes, Overrides[0], i, end - i + 1);

                if (i < 0)
                {
                    return false;
                }

                int k = 1;

                while (k < Overrides.Length && record.Bytes[i + k] == Overrides[k])
                {
                    k++;
                }

                if (k == Overrides.Length)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The records a save leaves out: those made of a reference's styles that are still its own and nothing uses.</summary>
        internal HashSet<DxfItem> UnusedUnfiled()
        {
            var unused = new HashSet<DxfItem>();

            if (Unfiled == null)
            {
                return unused;
            }

            foreach (string table in new[] { "STYLE", "DIMSTYLE" })
            {
                foreach (DxfItem item in TableItems(table))
                {
                    if (IsUnfiled(item) && (FlagsOfRecord(item) & 16) != 0)
                    {
                        unused.Add(item);
                    }
                }
            }

            if (unused.Count > 0)
            {
                unused.ExceptWith(UsedStyles());
            }

            return unused;
        }

        /// <summary>
        /// Takes the unused styles of references out of the file while it is written: disposed, they are back as they were.
        /// Null where there is none to take out, or they are out already.
        /// </summary>
        internal IDisposable LeavingOutUnused()
        {
            if (Unfiled == null || _leftOut)
            {
                return null;
            }

            Flush();
            HashSet<DxfItem> unused = UnusedUnfiled();

            if (unused.Count == 0)
            {
                return null;
            }

            EndBulkPlace();
            var back = new StylesLeftOut(this);

            foreach (DxfItem item in unused)
            {
                if (item.First < 0)
                {
                    back.Pieces.Add(new KeyValuePair<Piece, List<Rec>>(item.Piece, item.Piece.Records));
                    item.Piece.Records = new List<Rec>();
                    continue;
                }

                if (_slots == null)
                {
                    _slots = new List<Piece>[_starts.Length];
                    back.MadeSlots = true;
                }

                back.Slots.Add(new KeyValuePair<int, List<Piece>>(item.First, _slots[item.First]));
                _slots[item.First] = new List<Piece>();
            }

            _leftOut = true;
            return back;
        }

        private bool _leftOut;

        private sealed class StylesLeftOut : IDisposable
        {
            private readonly DxfFile _file;

            internal StylesLeftOut(DxfFile file) => _file = file;

            internal List<KeyValuePair<Piece, List<Rec>>> Pieces { get; } = new List<KeyValuePair<Piece, List<Rec>>>();

            internal List<KeyValuePair<int, List<Piece>>> Slots { get; } = new List<KeyValuePair<int, List<Piece>>>();

            internal bool MadeSlots { get; set; }

            public void Dispose()
            {
                foreach (KeyValuePair<Piece, List<Rec>> pair in Pieces)
                {
                    pair.Key.Records = pair.Value;
                }

                foreach (KeyValuePair<int, List<Piece>> pair in Slots)
                {
                    _file._slots[pair.Key] = pair.Value;
                }

                if (MadeSlots)
                {
                    _file._slots = null;
                }

                _file._leftOut = false;
            }
        }

        /// <summary>
        /// The work of <see cref="DxfDatabase.BringReferenceStyles(DxfDatabase, string, bool)"/>, for every reference given at
        /// once: this drawing's records are read once for all of them, not once for each (20 references of 15 styles walked
        /// 400 records three times apiece). The text styles first, for a dimension style points at one.
        /// </summary>
        internal bool BringReferenceStyles(
            IReadOnlyList<KeyValuePair<string, DxfFile>> references,
            bool retain,
            bool write
        )
        {
            // A drawing with no subclass markers holds no record of a reference's style.
            if (!HasMarkers || references.Count == 0)
            {
                return false;
            }

            bool changes = false;
            var gone = new List<DxfItem>();
            var made = new List<string>();

            foreach (string table in new[] { "STYLE", "DIMSTYLE" })
            {
                // This drawing's records with a | by name, the first of two, and by the reference's name, in the order of the
                // table.
                var mine = new Dictionary<string, DxfItem>(StringComparer.OrdinalIgnoreCase);
                var under = new Dictionary<string, List<KeyValuePair<string, DxfItem>>>(
                    StringComparer.OrdinalIgnoreCase
                );

                foreach (DxfItem item in TableItems(table))
                {
                    string name = NameOfRecord(item);
                    int bar = name.IndexOf('|');

                    if (bar <= 0)
                    {
                        continue;
                    }

                    if (!mine.ContainsKey(name))
                    {
                        mine.Add(name, item);
                    }

                    string of = name.Substring(0, bar);

                    if (!under.TryGetValue(of, out List<KeyValuePair<string, DxfItem>> list))
                    {
                        under.Add(of, list = new List<KeyValuePair<string, DxfItem>>());
                    }

                    list.Add(new KeyValuePair<string, DxfItem>(name, item));
                }

                foreach (KeyValuePair<string, DxfFile> reference in references)
                {
                    changes |= BringStyles(
                        reference.Value,
                        reference.Key,
                        table,
                        mine,
                        under,
                        retain,
                        write,
                        gone,
                        made
                    );
                }
            }

            if (made.Count > 0)
            {
                var unfiled = new HashSet<string>(Unfiled ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
                unfiled.UnionWith(made);
                Unfiled = unfiled;
            }

            return DropStyles(gone, write) || changes;
        }

        // The records of one table of one reference: brought, refreshed, or noted as gone.
        private bool BringStyles(
            DxfFile origin,
            string xref,
            string table,
            Dictionary<string, DxfItem> mine,
            Dictionary<string, List<KeyValuePair<string, DxfItem>>> under,
            bool retain,
            bool write,
            List<DxfItem> gone,
            List<string> made
        )
        {
            string prefix = xref + "|";
            bool changes = false;
            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // What the records of the drawing referenced point at, by handle: a dimension style's text style, arrows and
            // linetypes. Read where the first record that points at something is written.
            Dictionary<ulong, KeyValuePair<string, string>> theirs = null;

            foreach (DxfItem item in origin.TableItems(table).ToArray())
            {
                string own = origin.NameOfRecord(item);
                named.Add(prefix + own);

                // A style of a reference nested in this one comes under the nested reference's own name; a shape file's
                // style has none.
                if (
                    own.Length == 0
                    || own.IndexOf('|') >= 0
                    || (table == "STYLE" && (origin.FlagsOfRecord(item) & 1) != 0)
                )
                {
                    continue;
                }

                string name = prefix + own;
                mine.TryGetValue(name, out DxfItem kept);

                if (kept != null)
                {
                    int flags = FlagsOfRecord(kept);

                    if ((flags & 16) == 0)
                    {
                        continue;
                    }

                    if (retain && !IsUnfiled(kept))
                    {
                        changes |= (flags & 32) == 0;

                        if (write && (flags & 32) == 0)
                        {
                            SetCommon(kept, 70, (flags | 32).ToString(CultureInfo.InvariantCulture));
                        }

                        continue;
                    }
                }

                theirs = theirs ?? PointedRecords(origin);
                List<KeyValuePair<int, string>> groups = StyleGroups(origin, item, table, name, theirs, prefix);

                if (kept != null && SameGroups(groups, StyleGroups(this, kept, table, null, null, null)))
                {
                    continue;
                }

                changes = true;

                if (write)
                {
                    WriteStyle(kept, table, groups, made);
                }
            }

            // Those the drawing referenced holds no longer, in the order of the table; one of a reference nested in this one
            // comes and goes with that one.
            if (under.TryGetValue(xref, out List<KeyValuePair<string, DxfItem>> held))
            {
                foreach (KeyValuePair<string, DxfItem> one in held)
                {
                    if (
                        !named.Contains(one.Key)
                        && one.Key.IndexOf('|', prefix.Length) < 0
                        && (FlagsOfRecord(one.Value) & 16) != 0
                    )
                    {
                        gone.Add(one.Value);
                    }
                }
            }

            return changes;
        }

        // The records of the drawing referenced a dimension style can point at, each by its handle: its table and its name.
        private static Dictionary<ulong, KeyValuePair<string, string>> PointedRecords(DxfFile origin)
        {
            var found = new Dictionary<ulong, KeyValuePair<string, string>>();

            foreach (string table in new[] { "STYLE", "LTYPE", "BLOCK_RECORD" })
            {
                foreach (DxfItem item in origin.TableItems(table))
                {
                    if (TryHex(origin.HandleOf(item) ?? string.Empty, out ulong handle))
                    {
                        found[handle] = new KeyValuePair<string, string>(table, origin.NameOfRecord(item));
                    }
                }
            }

            return found;
        }

        private static bool SameGroups(List<KeyValuePair<int, string>> one, List<KeyValuePair<int, string>> other)
        {
            if (one.Count != other.Count)
            {
                return false;
            }

            for (int i = 0; i < one.Count; i++)
            {
                if (
                    one[i].Key != other[i].Key
                    || !string.Equals(one[i].Value, other[i].Value, StringComparison.Ordinal)
                )
                {
                    return false;
                }
            }

            return true;
        }

        // The groups of a style record after its markers, without its handle, owner and reactors. Given a name, those to write of
        // a record of the origin: under that name, flagged 48, what it points at named as this drawing has it, and without the
        // groups this drawing's version has not.
        private List<KeyValuePair<int, string>> StyleGroups(
            DxfFile file,
            DxfItem item,
            string table,
            string name,
            Dictionary<ulong, KeyValuePair<string, string>> theirs,
            string prefix
        )
        {
            Rec record = file.RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            var groups = new List<KeyValuePair<int, string>>(pairs.Count);
            bool braced = false;
            int seventies = 0;
            int handleCode = table == "DIMSTYLE" ? 105 : 5;

            for (int i = 1; i < pairs.Count; i++)
            {
                int code = pairs[i].Code;
                string text = file.Text(record, pairs[i]);

                if (code == 102)
                {
                    braced = text.Trim().StartsWith("{", StringComparison.Ordinal);
                    continue;
                }

                if (braced || code == 999 || (i < data && (code == handleCode || code == 330 || code == 100)))
                {
                    continue;
                }

                if (name == null)
                {
                    groups.Add(new KeyValuePair<int, string>(code, text));
                    continue;
                }

                if (i < data)
                {
                    seventies += code == 70 ? 1 : 0;

                    if (code == 2)
                    {
                        text = name;
                    }
                    else if (code == 70 && seventies == 1)
                    {
                        int flags = int.TryParse(
                            text.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int read
                        )
                            ? read
                            : 0;
                        text = ((flags & 5) | 48).ToString(CultureInfo.InvariantCulture);
                    }
                    else if (SinceOf(table, code, seventies > 1) > Style.Version)
                    {
                        continue;
                    }
                    else if (IsPointer(code))
                    {
                        text = Named(text, theirs, prefix);

                        if (text == null)
                        {
                            continue;
                        }
                    }
                }
                else if (code == 1005)
                {
                    continue;
                }

                groups.Add(new KeyValuePair<int, string>(code, text));
            }

            return groups;
        }

        // The handle in this drawing of what a pointer of the drawing referenced points at: a text style or linetype under the
        // reference's name, an arrow block of the same name, ByBlock, ByLayer and Continuous as they are; null where there is none.
        private string Named(string pointer, Dictionary<ulong, KeyValuePair<string, string>> theirs, string prefix)
        {
            if (
                !TryHex(pointer.Trim(), out ulong handle)
                || !theirs.TryGetValue(handle, out KeyValuePair<string, string> of)
            )
            {
                return null;
            }

            string wanted = of.Value;

            if (
                of.Key == "STYLE"
                || (
                    of.Key == "LTYPE"
                    && !string.Equals(wanted, "ByBlock", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(wanted, "ByLayer", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(wanted, "Continuous", StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                wanted = prefix + wanted;
            }

            foreach (DxfItem item in TableItems(of.Key))
            {
                if (string.Equals(NameOfRecord(item), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return HandleOf(item);
                }
            }

            return null;
        }

        // A style record written: a new one at the end of its table, noted as written only where used; one there already, its
        // handle kept, with the groups given.
        private void WriteStyle(DxfItem kept, string table, List<KeyValuePair<int, string>> groups, List<string> added)
        {
            foreach (KeyValuePair<int, string> group in groups)
            {
                if (group.Key == 1001)
                {
                    EnsureApplication(group.Value.Trim());
                }
            }

            if (kept != null)
            {
                Editable(kept);
                Rec head = RecordAt(kept, 0);
                List<Pair> pairs = PairsOf(head);
                var b = new Builder(this);
                int markers = 0;

                for (int i = 0; i < pairs.Count && markers < 2; i++)
                {
                    b.Raw(head, pairs[i]);
                    markers += pairs[i].Code == 100 ? 1 : 0;
                }

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }

                PutRecord(kept, 0, b);
                Edited();
                return;
            }

            DxfItem made = AddTableRecord(
                table,
                table == "STYLE" ? "AcDbTextStyleTableRecord" : "AcDbDimStyleTableRecord",
                b =>
                {
                    foreach (KeyValuePair<int, string> group in groups)
                    {
                        b.Group(group.Key, group.Value);
                    }
                }
            );

            if (made != null)
            {
                added.Add(HandleOf(made));
                Edited();
            }
        }
    }
}
