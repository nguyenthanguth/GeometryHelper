using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        // The dynamic blocks of a drawing saved in a version before R2010. AutoCAD 2021 saves one into R2000, R2004 or R2007
        // under an anonymous name (*U1, flags 1), its true name in the extended data of the BLOCK_RECORD, and gives the name
        // back on opening (measured with drawings of R2000, and with drawings of its own saved down and edited by hand).

        // The applications of the true name. Which of the two AutoCAD writes was not found out: the one a block has is kept.
        private static readonly string[] TrueNameData = { "AcDbDynamicBlockTrueName2", "AcDbDynamicBlockTrueName" };

        // The anonymous name each dynamic block was read under, by the handle of its record: a save into an old version
        // gives it again where it is still free, so that a drawing read and saved keeps its bytes.
        private Dictionary<string, string> _readAnonymous;

        /// <summary>
        /// Gives each dynamic block kept under an anonymous name <c>*U</c> its true name, as AutoCAD 2021 does on opening a
        /// drawing of any version: a block with its evaluation graph whose true name is not empty and does not begin with
        /// <c>*</c>. A name the drawing has, letters of either case the same, is followed by <c>$0$</c>, <c>$1$</c> and on,
        /// in the order of the block table, and written so into the extended data.
        /// </summary>
        private void TakeTrueNames()
        {
            var blocks = new List<DxfBlockTableRecord>();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> taken = null;

            foreach (DxfBlockTableRecord block in _blockTable)
            {
                string old = block.Name;

                if (old == null || !old.StartsWith("*U", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string application = TrueNameData.FirstOrDefault(a => block.GetXDataForApplication(a) != null);
                string name =
                    application == null
                        ? null
                        : block
                            .GetXDataForApplication(application)
                            .FirstOrDefault(g => g.TypeCode == 1000)
                            .Value?.Trim();

                if (string.IsNullOrEmpty(name) || name[0] == '*' || !block.IsDynamicBlock || names.ContainsKey(old))
                {
                    continue;
                }

                taken = taken ?? new HashSet<string>(_blockTable.Select(b => b.Name), StringComparer.OrdinalIgnoreCase);
                string given = name;

                for (int n = 0; !taken.Add(given); n++)
                {
                    given = name + "$" + n.ToString(CultureInfo.InvariantCulture) + "$";
                }

                if (given != name)
                {
                    WriteTrueName(block, application, given);
                }

                blocks.Add(block);
                names.Add(old, given);
                _readAnonymous = _readAnonymous ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _readAnonymous[block.Handle ?? string.Empty] = old;
            }

            Name(blocks, names, false);
        }

        /// <summary>
        /// The file as AutoCAD 2021 saves it into a version from R2000 to R2007: each dynamic block under an anonymous name,
        /// flags 1, its true name in the extended data of its record. Null where the version is another, or the drawing has
        /// no dynamic block: the file is then saved as it stands. A copy: the drawing keeps its names.
        /// </summary>
        /// <param name="file">The file about to be saved.</param>
        /// <param name="target">The number of the version it is saved in, as 1015.</param>
        /// <param name="dwg">Whether a DWG is written: of R2000 or R2004 it leaves the graph of a block with constraints or
        /// parameters of them out, and the block, ordinary there, keeps its name.</param>
        internal DxfFile WithAnonymousNames(DxfFile file, int target, bool dwg = false)
        {
            if (target < 1015 || target >= 1024)
            {
                return null;
            }

            List<string> dynamic = _blockTable
                .Where(b => !b.IsAnonymous && !b.IsLayout && !b.IsDependent && b.IsDynamicBlock)
                .Where(b =>
                    !dwg
                    || target >= 1021
                    || (
                        b.ConstraintParameters.Count == 0
                        && b.GeometricConstraints.Count == 0
                        && b.UserParameters.Count == 0
                    )
                )
                .Select(b => b.Handle)
                .ToList();

            if (dynamic.Count == 0)
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A name of two blocks, which only a drawing of another program has, says of no INSERT which it places: kept.
            var twice = new HashSet<string>(
                copy._blockTable.Select(b => b.Name).Where(n => !taken.Add(n)),
                StringComparer.OrdinalIgnoreCase
            );
            var blocks = new List<DxfBlockTableRecord>();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var rest = new List<DxfBlockTableRecord>();

            foreach (string handle in dynamic)
            {
                DxfBlockTableRecord block = copy._blockTable.ByHandle(handle);

                if (block == null || twice.Contains(block.Name))
                {
                    continue;
                }

                string application = TrueNameData.FirstOrDefault(a => block.GetXDataForApplication(a) != null)
                    ?? "AcDbDynamicBlockTrueName";
                IReadOnlyList<DxfTypedValue> data = block.GetXDataForApplication(application);

                if (data?.FirstOrDefault(g => g.TypeCode == 1000).Value != block.Name)
                {
                    WriteTrueName(block, application, block.Name);
                }

                if (_readAnonymous != null && _readAnonymous.TryGetValue(handle, out string read) && taken.Add(read))
                {
                    blocks.Add(block);
                    names.Add(block.Name, read);
                }
                else
                {
                    rest.Add(block);
                }
            }

            int number = 1;

            foreach (DxfBlockTableRecord block in rest)
            {
                string anonymous;

                do
                {
                    anonymous = "*U" + number++.ToString(CultureInfo.InvariantCulture);
                } while (!taken.Add(anonymous));

                blocks.Add(block);
                names.Add(block.Name, anonymous);
            }

            copy.Name(blocks, names, true);
            copy.File.CurrentTrueColor = file.CurrentTrueColor;
            copy.File.DwgIsolines = file.DwgIsolines;
            return copy.File;
        }

        // Renames the blocks together, with every record that names one, and flags each anonymous or not.
        private void Name(List<DxfBlockTableRecord> blocks, Dictionary<string, string> names, bool anonymous)
        {
            if (blocks.Count == 0)
            {
                return;
            }

            DxfBlockTableRecord.Rename(File, blocks, names, false);

            foreach (DxfBlockTableRecord block in blocks)
            {
                block.SetAnonymous(anonymous);
            }
        }

        private static void WriteTrueName(DxfBlockTableRecord block, string application, string name) =>
            block.WriteXData(new[] { new DxfTypedValue(1001, application), new DxfTypedValue(1000, name) }, false);
    }
}
