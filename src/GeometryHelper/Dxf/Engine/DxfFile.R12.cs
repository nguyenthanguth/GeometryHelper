using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GeometryHelper.Dxf
{
    /// <summary>The sections and tables a drawing of R12 is drawn by, put into the bytes of a file that is without them.</summary>
    internal sealed partial class DxfFile
    {
        // The tables a dimension, a layer, a style or extended data needs, in AutoCAD's order, each with the record AutoCAD
        // makes in a new one. AutoCAD 2021 takes a file without VIEW and UCS, and refuses extended data of an application
        // that is in no APPID table. The dimension style Standard is added by the drawing, as any style is.
        private static readonly KeyValuePair<string, string>[] R12Needed =
        {
            new KeyValuePair<string, string>("LTYPE", "0|LTYPE|2|Continuous|70|0|3|Solid line|72|65|73|0|40|0.0"),
            new KeyValuePair<string, string>("LAYER", "0|LAYER|2|0|70|0|62|7|6|Continuous"),
            new KeyValuePair<string, string>(
                "STYLE",
                "0|STYLE|2|Standard|70|0|40|0.0|41|1.0|50|0.0|71|0|42|0.2|3|txt|4|"
            ),
            new KeyValuePair<string, string>("APPID", "0|APPID|2|ACAD|70|0"),
            new KeyValuePair<string, string>("DIMSTYLE", null),
        };

        /// <summary>
        /// The bytes of the file as read with the HEADER, TABLES and BLOCKS sections and the tables of a drawing of R12 it is
        /// without put in, every other byte as it was; null where it has them all. For a file not yet changed.
        /// </summary>
        internal byte[] WithR12Sections()
        {
            var missing = new List<string>();

            foreach (KeyValuePair<string, string> table in R12Needed)
            {
                if (TableItem(table.Key) != null)
                {
                    continue;
                }

                missing.AddRange(new[] { "0", "TABLE", "2", table.Key, "70", table.Value == null ? "0" : "1" });

                if (table.Value != null)
                {
                    missing.AddRange(table.Value.Split('|'));
                }

                missing.AddRange(new[] { "0", "ENDTAB" });
            }

            bool noHeader = !HasSection("HEADER");
            bool noTables = !HasSection("TABLES");
            bool noBlocks = !HasSection("BLOCKS");

            if (missing.Count == 0 && !noHeader && !noBlocks)
            {
                return null;
            }

            int entities = _sections.First(s => s.Name == "ENTITIES").First;
            int blocks = noBlocks ? entities : _sections.First(s => s.Name == "BLOCKS").First;
            var put = new List<KeyValuePair<int, IEnumerable<string>>>();

            if (noHeader)
            {
                put.Add(Before(_sections[0].First, "0", "SECTION", "2", "HEADER", "0", "ENDSEC"));
            }

            if (noTables)
            {
                put.Add(
                    new KeyValuePair<int, IEnumerable<string>>(
                        blocks,
                        new[] { "0", "SECTION", "2", "TABLES" }.Concat(missing).Concat(new[] { "0", "ENDSEC" })
                    )
                );
            }
            else if (missing.Count > 0)
            {
                put.Add(
                    new KeyValuePair<int, IEnumerable<string>>(_sections.First(s => s.Name == "TABLES").Last, missing)
                );
            }

            if (noBlocks)
            {
                put.Add(Before(entities, "0", "SECTION", "2", "BLOCKS", "0", "ENDSEC"));
            }

            int feed = Array.IndexOf(_bytes, (byte)'\n', 0, _length);
            string newline = feed > 0 && _bytes[feed - 1] == (byte)'\r' ? "\r\n" : "\n";
            var made = new MemoryStream(_length + 1024);
            int from = 0;

            // By the record they stand before, those before one record in the order given.
            foreach (KeyValuePair<int, IEnumerable<string>> lines in put.OrderBy(p => p.Key))
            {
                int at = _starts[lines.Key];
                made.Write(_bytes, from, at - from);
                byte[] added = Encoding.ASCII.GetBytes(string.Join(newline, lines.Value) + newline);
                made.Write(added, 0, added.Length);
                from = at;
            }

            made.Write(_bytes, from, _length - from);
            return made.ToArray();

            KeyValuePair<int, IEnumerable<string>> Before(int record, params string[] lines) =>
                new KeyValuePair<int, IEnumerable<string>>(record, lines);
        }
    }
}
