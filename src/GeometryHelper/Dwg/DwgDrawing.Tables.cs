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
    }
}
