using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// The drawing with what AutoCAD 2021 gives a DXF of R12 written without it on opening it: the HEADER and BLOCKS
        /// sections, the tables LTYPE, LAYER, STYLE, APPID and DIMSTYLE, and the dimension style Standard. For the presenter,
        /// which draws in such a file. A drawing just read that has the sections and tables is given back, Standard added to
        /// it where it has none; one that lacks any is read anew from its bytes with them put in, its <see cref="Filename"/>
        /// and <see cref="OriginalFileName"/> kept. A drawing of another version, older than R12 too, is given back as it is:
        /// AutoCAD discards one of R11 or older saved with a dimension style of R12.
        /// </summary>
        /// <param name="stop">What stops the reading anew.</param>
        /// <returns>The drawing.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the drawing is read anew.</exception>
        internal DxfDatabase CompletedR12(CancellationToken stop = default)
        {
            if (
                File.IsDetached
                || File.Supports(1012)
                || (Version != null && !string.Equals(Version, "AC1009", StringComparison.OrdinalIgnoreCase))
            )
            {
                return this;
            }

            DxfDatabase made = this;
            byte[] bytes = File.WithR12Sections();

            if (bytes != null)
            {
                // A drawing changed since it was read, as one Recover has repaired, is not in the bytes it was read from:
                // they are written first, and the sections put into those.
                if (File.EditCount != 0)
                {
                    var saved = new MemoryStream();
                    Save(saved);
                    byte[] now = saved.ToArray();
                    bytes = Open(now, now.Length, stop).File.WithR12Sections() ?? now;
                }

                made = Open(bytes, bytes.Length, stop);
                made._filename = _filename;
                made._originalFileName = _originalFileName;
            }

            // A DIMSTYLE table without its ENDTAB, as a damaged file may have, takes no record: it is read as it is.
            if (!made.DimStyleTable.Has("Standard") && made.File.IsTableClosed("DIMSTYLE"))
            {
                made.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "Standard" });
            }

            return made;
        }
    }
}
