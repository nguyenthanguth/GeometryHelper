using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The dimension style table of a DXF file, as AutoCAD's <c>DimStyleTable</c>: its styles in the order of the file, each a
    /// <see cref="DxfDimStyleTableRecord"/>, found by name and added to.
    /// </summary>
    /// <remarks>
    /// <c>db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "GH_25", Dimasz = 2.5, Dimtxt = 2.5 })</c> adds the style
    /// GH_25, its arrowheads and its texts 2.5 long and high, every other variable AutoCAD's own. The handles a file of R2000
    /// or later lists in the table's head (71 and 340, as AutoCAD writes them) are kept in step with the styles added and
    /// erased: a new style goes first, and where the list then has more than six the seventh goes, as AutoCAD 2021 does, so
    /// that of the styles L1 to L8 added to a new drawing it lists L8 to L3. A table whose head lists none, as ezdxf writes
    /// one, is left so.
    /// </remarks>
    public sealed class DxfDimStyleTable : DxfSymbolTable, IEnumerable<DxfDimStyleTableRecord>
    {
        private readonly DxfFile _file;

        internal DxfDimStyleTable(DxfFile file, DxfItem item)
            : base(item)
        {
            _file = file;
        }

        /// <summary>
        /// Gets the style of a name, letters of either case the same.
        /// </summary>
        /// <param name="key">The name.</param>
        /// <returns>The style.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the table has no style of the name.</exception>
        public new DxfDimStyleTableRecord this[string key] => (DxfDimStyleTableRecord)base[key];

        /// <summary>Gets an enumerator over the styles, in the order of the file, those added after them.</summary>
        /// <returns>The enumerator.</returns>
        public new IEnumerator<DxfDimStyleTableRecord> GetEnumerator()
        {
            foreach (DxfItem item in _file.TableItems("DIMSTYLE").ToArray())
            {
                yield return DxfDimStyleTableRecord.Of(item);
            }
        }

        IEnumerator<DxfDimStyleTableRecord> IEnumerable<DxfDimStyleTableRecord>.GetEnumerator() => GetEnumerator();

        private protected override IEnumerable<DxfSymbolTableRecord> Records()
        {
            foreach (DxfDimStyleTableRecord record in this)
            {
                yield return record;
            }
        }

        private protected override void AddRecord(DxfSymbolTableRecord record)
        {
            if (!(record is DxfDimStyleTableRecord style))
            {
                throw new ArgumentException(
                    "The dimension style table takes a DxfDimStyleTableRecord, and was given a "
                        + record.GetType().Name
                        + ".",
                    "value"
                );
            }

            style.AddTo(_file);
        }

        /// <summary>
        /// Lists a handle in the head of the DIMSTYLE table, or takes one out of it, its count (71) kept as many as it lists
        /// (340), as AutoCAD writes the head from R2000 on; nothing where the head lists none.
        /// </summary>
        internal static void ListHandle(DxfFile file, string handle, bool listed) =>
            ListHandles(file, new[] { handle }, listed);

        /// <summary>
        /// Lists a new style in the head as AutoCAD 2021 does: first of the list; but a style of a kind of dimension,
        /// <c>GH$0</c>, whose <c>GH</c> the table has, is not listed, and <c>GH</c> goes first instead.
        /// </summary>
        internal static void ListNew(DxfFile file, string name, string handle)
        {
            int length = name.Length;

            if (length > 2 && name[length - 2] == '$' && char.IsDigit(name[length - 1]))
            {
                string parent = name.Substring(0, length - 2);

                foreach (DxfItem item in file.TableItems("DIMSTYLE"))
                {
                    if (
                        !item.IsRemoved
                        && string.Equals(
                            DxfReader.NameOf(file.ValueOf(item, 2) ?? string.Empty),
                            parent,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        handle = file.HandleOf(item);
                        ListHandle(file, handle, false);
                        break;
                    }
                }
            }

            ListHandle(file, handle, true);
        }

        /// <summary>
        /// <see cref="ListHandle"/> for many handles, the head read and written once: 2 000 styles listed one at a time took
        /// 0.33 s. A null handle is passed over.
        /// </summary>
        internal static void ListHandles(DxfFile file, IReadOnlyList<string> handles, bool listed)
        {
            DxfItem table = file.TableItem("DIMSTYLE");

            if (table == null || handles.All(h => h == null))
            {
                return;
            }

            var groups = new DxfDimGroups(table);
            int count = groups.Find(71, groups.All);

            if (count < 0)
            {
                return;
            }

            if (listed)
            {
                // At the front of the list, as AutoCAD 2021's -DIMSTYLE Save puts a new style.
                int last = count;

                foreach (string handle in handles)
                {
                    if (handle != null)
                    {
                        groups.Insert(++last, new KeyValuePair<int, string>(340, handle));
                    }
                }

                TrimList(groups, count, last - count);
            }
            else
            {
                for (int i = groups.List.Count - 1; i > count; i--)
                {
                    if (
                        groups.List[i].Key == 340
                        && handles.Any(h => h != null && DxfDatabase.SameHandle(groups.List[i].Value.Trim(), h))
                    )
                    {
                        groups.RemoveAt(i);
                    }
                }
            }

            int listedCount = 0;

            foreach (KeyValuePair<int, string> group in groups.List)
            {
                listedCount += group.Key == 340 ? 1 : 0;
            }

            groups.List[count] = new KeyValuePair<int, string>(71, listedCount.ToString(CultureInfo.InvariantCulture));
            groups.Write(new[] { 70, 100, 71, 340 });
        }

        // As AutoCAD 2021: a style put first takes out the seventh of the list, where the list then has more than six; so
        // a list it starts holds the six newest, and a longer one, as a file may give it, keeps its length. Styles listed
        // together are as so many put first one by one.
        private static void TrimList(DxfDimGroups groups, int count, int added)
        {
            const int Kept = 6;
            var listed = new List<int>();

            for (int i = count + 1; i < groups.List.Count; i++)
            {
                if (groups.List[i].Key == 340)
                {
                    listed.Add(i);
                }
            }

            for (int i = Kept + Math.Min(added, listed.Count - Kept) - 1; i >= Kept; i--)
            {
                groups.RemoveAt(listed[i]);
            }
        }
    }
}
