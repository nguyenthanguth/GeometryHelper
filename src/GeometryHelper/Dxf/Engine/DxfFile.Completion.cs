using System;
using System.Collections.Generic;
using System.Linq;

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

        /// <summary>
        /// Whether the file is of R13 or later and lacks what AutoCAD 2021 discards it (or crashes) without: a section, one of
        /// the nine symbol tables, a record a table must have or that a record of the drawing names, the block of a space or of
        /// a block record, the root dictionary, the plot style of a layer, a handle or subclass marker of a record, or a
        /// <c>$HANDSEED</c> above every handle. The file is not changed.
        /// </summary>
        internal bool LacksForAutoCad()
        {
            // A file that names no version and has no block records is read by AutoCAD as of R12, whatever its records
            // hold.
            if (
                _detached
                || !Style.Markers
                || (Version == null && TableItem("BLOCK_RECORD") == null && !HasSection("OBJECTS"))
            )
            {
                return false;
            }

            Flush();

            if (Version != null && !Supports(1012))
            {
                return false;
            }

            if (
                Version == null
                || _walkedBare
                || !HasSection("HEADER")
                || !HasSection("TABLES")
                || !HasSection("BLOCKS")
                || !HasSection("OBJECTS")
                || !(RootDictionary() is Rec root)
                // R2000 brought the plot styles; without their dictionary AUDIT finds that of every layer invalid.
                || (Supports(1015) && Entry(root, "ACAD_PLOTSTYLENAME") == null)
                || !_header.TryGetValue("$HANDSEED", out IReadOnlyList<DxfTypedValue> seed)
                || seed.Count == 0
                || !TryHex(seed[0].Value.Trim(), out ulong next)
                || next <= _walkedHandle
            )
            {
                return true;
            }

            var names = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach ((string table, string[] records) in Demanded)
            {
                if (TableItem(table) == null)
                {
                    return true;
                }

                var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                names.Add(table, held);

                foreach (Rec record in TableRecords(table))
                {
                    DxfReader.Record read = Record(record);
                    held.Add(DxfReader.NameOf(read.Text(2) ?? string.Empty));

                    // R2000 brought the plot style of a layer.
                    if (table == "LAYER" && Supports(1015) && read.Text(390) == null)
                    {
                        return true;
                    }
                }

                if (!records.All(held.Contains))
                {
                    return true;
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
                return true;
            }

            // What AutoCAD makes itself, or reads without a record: the layer of an entity, ByLayer, ByBlock and Continuous,
            // the styles Standard.
            return _walkedNames.Any(named =>
            {
                string name = DxfReader.NameOf(named.Name);
                return name.Length > 0 && !NeedsNoRecord(named.Table, name) && !names[named.Table].Contains(name);
            });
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

        /// <summary>Whether a block record has the group 281 R2007 brought it.</summary>
        internal bool HasBlockRecordsOf2007() =>
            TableRecords("BLOCK_RECORD").Exists(record => Record(record).Text(281) != null);

        /// <summary>The first handle no record of the file has and no group points to, at least <c>$HANDSEED</c>.</summary>
        internal ulong FirstFreeHandle()
        {
            KnowHandles();
            return _nextHandle;
        }
    }
}
