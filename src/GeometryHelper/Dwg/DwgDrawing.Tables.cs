using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dwg
{
    internal sealed partial class DwgDrawing
    {
        /// <summary>The handles of the tables changed since the drawing was read; null where none is told.</summary>
        public IEnumerable<string> ChangedTables;

        private HashSet<ulong> _changed;

        /// <summary>Whether a table has been changed since the drawing was read.</summary>
        public bool IsChanged(DwgRecord table)
        {
            if (_changed == null)
            {
                _changed = new HashSet<ulong>();

                foreach (string handle in ChangedTables ?? Array.Empty<string>())
                {
                    if (ulong.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong read))
                    {
                        _changed.Add(read);
                    }
                }
            }

            return table != null && _changed.Contains(table.Handle);
        }

        /// <summary>
        /// Lets no TABLECONTENT of a changed table go as the DWG it was read from held it: one the reader could not read, as of
        /// a table with a block that has attributes in a cell, is made anew of the table's groups. AutoCAD 2021 draws a table by
        /// this content, so that every edit of such a table was lost in a DWG written in its own version.
        /// </summary>
        public void MakeChangedContents()
        {
            foreach (DwgRecord record in Objects)
            {
                if (record.Raw == null || record.Type != "TABLECONTENT")
                {
                    continue;
                }

                DwgRecord table = Find(record.Owner);

                for (int up = 0; up < 3 && table != null && table.Type != "ACAD_TABLE"; up++)
                {
                    table = Find(table.Owner);
                }

                if (IsChanged(table))
                {
                    record.LeftContent = record.Raw.Content;
                    record.Raw = null;
                }
            }
        }
    }
}
