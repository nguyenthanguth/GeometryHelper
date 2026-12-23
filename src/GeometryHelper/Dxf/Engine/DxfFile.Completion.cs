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

        // How many handles from $HANDSEED on AutoCAD 2021 may take for itself before it reads the record that has one: 3 in
        // the drawings the library makes, up to 12 in one AutoCAD wrote. A record with such a handle is "already in use".
        private const int TakenFromSeed = 16;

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

            AutoCadLacks lacks = next == 0 || TakesHandleFrom(next) ? AutoCadLacks.Seed : AutoCadLacks.Nothing;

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

            // What AutoCAD makes itself, or reads without a record: the layer of an entity, ByLayer, ByBlock and Continuous,
            // the styles Standard. A name that ends in ~ is one AutoCAD opens a file with and no record of it.
            foreach ((string table, string word) in _walkedNames)
            {
                bool tolerated = table[table.Length - 1] == '~';
                string kind = tolerated ? table.Substring(0, table.Length - 1) : table;
                string name = DxfReader.NameOf(word);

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

        // Whether a record has one of the first handles from $HANDSEED on, which AutoCAD takes for itself.
        private bool TakesHandleFrom(ulong seed)
        {
            if (_walkedHandle < seed)
            {
                return false;
            }

            foreach (Section section in _sections)
            {
                for (int i = section.First; section.Name != "HEADER" && i <= section.Last; i++)
                {
                    DxfReader.Record record = Record(Original(i));
                    string text = record.Type == "DIMSTYLE" ? record.Text(105) : record.Text(5);

                    if (
                        text != null
                        && TryHex(text.Trim(), out ulong handle)
                        && handle >= seed
                        && handle - seed < TakenFromSeed
                    )
                    {
                        return true;
                    }
                }
            }

            return false;
        }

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

    // How much AutoCAD 2021 minds what a file lacks.
    [Flags]
    internal enum AutoCadLacks
    {
        Nothing = 0,

        // It opens the file as it is.
        Tolerated = 1,

        // It may find a handle in use; $HANDSEED written higher mends that.
        Seed = 2,

        // It discards the file, or crashes.
        Refused = 4,
    }
}
