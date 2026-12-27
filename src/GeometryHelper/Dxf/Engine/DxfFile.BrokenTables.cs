using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // What a file keeps of the broken tables joined as it was opened (DxfDatabase.TableBreaks.cs), and what is done to the
    // records of a copy to split them again.
    internal sealed partial class DxfFile
    {
        /// <summary>A broken table as it was read and as it was joined.</summary>
        internal sealed class JoinedTable
        {
            /// <summary>The table's record as the file had it.</summary>
            internal Rec Written;

            /// <summary>The table's record as joining left it.</summary>
            internal Rec Joined;

            /// <summary>
            /// The handle of the table style and its record as the file had it: the pieces stand among its reactors, which a
            /// saving takes out with the pieces.
            /// </summary>
            internal string Style;

            internal Rec WrittenStyle;

            /// <summary>The data of its XRECORD of breaks as joining left it.</summary>
            internal IReadOnlyList<DxfTypedValue> Breaks;

            /// <summary>The block records the pieces were drawn with, which a purge takes once the pieces are gone.</summary>
            internal readonly List<string> Blocks = new List<string>();

            /// <summary>The handles of the pieces.</summary>
            internal readonly List<string> Handles = new List<string>();

            /// <summary>The record of each later piece, after the handle of the record that stood before it.</summary>
            internal readonly List<KeyValuePair<ulong, Rec>> Pieces = new List<KeyValuePair<ulong, Rec>>();
        }

        /// <summary>The tables joined as the file was opened, by their handles; null for none.</summary>
        internal Dictionary<string, JoinedTable> JoinedTables { get; set; }

        /// <summary>Whether an XRECORD of the file holds the breaks of a table that has them, on or off.</summary>
        internal bool HasBrokenTables() =>
            RecordsOfType(name => name == "OBJECTS", type => type == "XRECORD").Any(HoldsBreaks);

        /// <summary>Whether an XRECORD holds the breaks of a table that has them, on or off.</summary>
        internal bool HoldsBreaks(DxfItem record) => HoldsBreaks(RecordAt(record, 0));

        private bool HoldsBreaks(Rec record)
        {
            var walk = new GroupWalk(record);
            bool run = false;

            while (walk.Next(out int code, out int valueStart, out int valueEnd))
            {
                if (code == 102)
                {
                    run = Holds(record.Bytes, valueStart, valueEnd, "ACAD_ROUNDTRIP_2008_TABLE_ENTITY");
                }
                else if (run && code == 70)
                {
                    return Text(record, valueStart, valueEnd).Trim() == "1";
                }
            }

            return false;
        }

        /// <summary>The handle of the record that stands before a piece's in the ENTITIES section as read; 0 where it has none.</summary>
        internal ulong HandleBefore(DxfItem item, IEnumerable<DxfItem> pieces)
        {
            if (item.First <= 0)
            {
                return 0;
            }

            var skipped = new HashSet<int>(pieces.Select(piece => piece.First));
            int at = item.First - 1;

            while (at > 0 && skipped.Contains(at))
            {
                at--;
            }

            return HandleOf(Original(at), out ulong handle) ? handle : 0;
        }

        // Each table style is given back the record the file had where the pieces gone from its reactors are all that changed
        // in it, less the pieces of the tables split anew.
        private void PutBackReactors(IReadOnlyList<JoinedTable> restored, Func<int, List<Rec>> at)
        {
            var back = new HashSet<string>(
                restored.SelectMany(table => table.Handles),
                StringComparer.OrdinalIgnoreCase
            );
            var gone = new HashSet<string>(
                JoinedTables?.Values.SelectMany(table => table.Handles) ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase
            );
            gone.UnionWith(back);

            foreach (
                JoinedTable table in restored
                    .Where(table => table.Style != null)
                    .GroupBy(table => table.Style)
                    .Select(group => group.First())
            )
            {
                DxfItem style = ObjectItem(table.Style);

                if (style == null || style.First < 0)
                {
                    continue;
                }

                List<string> was = Lines(table.WrittenStyle);

                if (Without(was, gone).SequenceEqual(Lines(RecordAt(style, 0))))
                {
                    var left = new HashSet<string>(gone, StringComparer.OrdinalIgnoreCase);
                    left.ExceptWith(back);
                    byte[] bytes = Encoded(was, left, table.WrittenStyle);
                    at(style.First)[0] = new Rec(bytes, 0, bytes.Length, table.WrittenStyle.Type);
                }
            }
        }

        // One character a byte, so that the lines kept go back as they came, whatever the file's code page.
        private static readonly System.Text.Encoding Bytes = System.Text.Encoding.GetEncoding(28591);

        private static List<string> Lines(Rec record)
        {
            var lines = new List<string>();

            for (int from = record.Start; from < record.End; )
            {
                int to = Array.IndexOf(record.Bytes, (byte)'\n', from, record.End - from);
                to = to < 0 ? record.End : to + 1;
                lines.Add(Bytes.GetString(record.Bytes, from, to - from));
                from = to;
            }

            return lines;
        }

        // The lines of a record without its pointers (330) to the handles given.
        private static IEnumerable<string> Without(List<string> lines, HashSet<string> handles)
        {
            for (int i = 0; i < lines.Count; i += 2)
            {
                if (lines[i].Trim() == "330" && i + 1 < lines.Count && handles.Contains(lines[i + 1].Trim()))
                {
                    continue;
                }

                yield return lines[i];

                if (i + 1 < lines.Count)
                {
                    yield return lines[i + 1];
                }
            }
        }

        private static byte[] Encoded(List<string> lines, HashSet<string> left, Rec was) =>
            left.Count == 0
                ? was.Bytes.Skip(was.Start).Take(was.End - was.Start).ToArray()
                : Bytes.GetBytes(string.Concat(Without(lines, left)));

        /// <summary>
        /// Puts a table's record back as the file had it, and the records of its pieces after those they stood after, in a
        /// copy made to be written and let go: the copy's items are not told.
        /// </summary>
        internal void PutBack(IReadOnlyList<(DxfItem Table, JoinedTable Joined)> tables)
        {
            var places = new SortedDictionary<int, List<Rec>>();

            List<Rec> At(int record)
            {
                if (!places.TryGetValue(record, out List<Rec> records))
                {
                    places.Add(record, records = Current(record, record + 1));
                }

                return records;
            }

            var stood = new Dictionary<ulong, int>();
            int end = -1;

            foreach (Section section in _sections)
            {
                if (section.Name != "ENTITIES")
                {
                    continue;
                }

                for (int i = section.First; i < section.Last; i++)
                {
                    if (HandleOf(Original(i), out ulong handle))
                    {
                        stood[handle] = i;
                    }

                    end = _types[i] == "ENDSEC" ? i - 1 : end;
                }

                end = end >= 0 ? end : section.Last - 1;
            }

            foreach ((DxfItem table, JoinedTable joined) in tables)
            {
                At(table.First)[0] = joined.Written;

                foreach (KeyValuePair<ulong, Rec> piece in joined.Pieces)
                {
                    // The record it stood after erased since: at the end of the section.
                    At(stood.TryGetValue(piece.Key, out int after) ? after : end).Add(piece.Value);
                }
            }

            PutBackReactors(tables.Select(table => table.Joined).ToList(), At);

            foreach (KeyValuePair<int, List<Rec>> place in places)
            {
                Put(place.Key, new List<Piece> { new Piece(place.Value) });
            }
        }
    }
}
