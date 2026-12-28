using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
                    bytes = OpenState(now, now.Length, stop).File.WithR12Sections() ?? now;
                }

                made = OpenState(bytes, bytes.Length, stop);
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

        // The empty drawing of each version a drawing of R12 is put into, made once: its text is the same every time.
        private static readonly ConcurrentDictionary<string, string> R12Skeletons = new ConcurrentDictionary<
            string,
            string
        >(StringComparer.Ordinal);

        // A new drawing of the version with AutoCAD's own dimension variables in place of the empty drawing's metric ones,
        // for the drawing converted to replace with its own.
        private static string R12Skeleton(string version)
        {
            DxfDatabase empty = Parse(
                DxfVersionConverter.WithoutDimensions(Empty(version), DxfVersions.Number(version))
            );
            empty.TakeLeftOutDimensions(new DxfDimStyleTableRecord());
            return empty.File.ToText();
        }

        /// <summary>The text of an empty drawing given the table style Standard.</summary>
        internal static string WithTableStyle(string skeleton)
        {
            DxfDatabase empty = Parse(skeleton);
            empty.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            empty.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var stream = new MemoryStream();
            empty.Save(stream);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>Whether the drawing is of R12: one that says AC1009, or that says no version and is not of R13 or later.</summary>
        internal bool IsR12 =>
            !File.Supports(1012)
            && (Version == null || string.Equals(Version, "AC1009", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// A new drawing of a later version holding what this drawing of R12 holds, as AutoCAD 2021 converts a drawing of R12
        /// to its own version on opening it; this drawing stays as it is. Every entity keeps its handle, layer, colour,
        /// linetype, extended data and place, and is given the subclass markers and owner the version has; a 2D polyline that
        /// is neither curve nor spline fitted and has no extended data on a vertex is made a lightweight polyline; the
        /// viewports keep their views. The header variables are those of the drawing, with AutoCAD's own for those a drawing
        /// of R12 leaves out (TEXTSIZE 0.2, MEASUREMENT 0, INSUNITS 0); the tables get the block records, and the drawing
        /// model space and paper space with the layouts Model and Layout1. A layer, linetype or application the entities name
        /// and no table holds is added. Text is read in the code page of the file and kept: a DXF from R2007 on is UTF-8.
        /// </summary>
        /// <param name="version">The version: AC1015 (R2000), AC1018, AC1021, AC1024, AC1027 or AC1032 (R2018).</param>
        /// <param name="said">What was read in another way than the file says, a sentence each; empty where nothing was.</param>
        /// <returns>The drawing, its <see cref="Filename"/> and <see cref="OriginalFileName"/> those of this one.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the version is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the version is none of those six.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the drawing is not of R12.</exception>
        /// <exception cref="NotSupportedException">Thrown when the drawing holds an entity R12 has not and that the conversion
        /// does not know, the message naming it: nothing is left out.</exception>
        /// <exception cref="OverflowException">Thrown when the drawing holds a handle above FFFFFFFF00000000, which leaves no
        /// room for those a later version needs. A <c>$HANDSEED</c> above it is passed over.</exception>
        public DxfDatabase ConvertR12(string version, out IReadOnlyList<string> said) =>
            ConvertR12(version, out said, CancellationToken.None);

        /// <summary>As <see cref="ConvertR12(string, out IReadOnlyList{string})"/>, stopped by a token.</summary>
        internal DxfDatabase ConvertR12(string version, out IReadOnlyList<string> said, CancellationToken stop)
        {
            if (version == null)
            {
                throw new ArgumentNullException(nameof(version));
            }

            string skeleton = R12Skeletons.GetOrAdd(version.Trim().ToUpperInvariant(), R12Skeleton);

            if (!IsR12 || File.IsDetached)
            {
                throw new InvalidOperationException("Only a drawing of R12 is converted, not one of " + Version + ".");
            }

            var told = new List<string>();
            byte[] bytes = DxfVersionConverter.FromR12(
                File,
                DxfVersions.Number(version),
                skeleton,
                told,
                stop,
                out int length,
                out string text
            );
            DxfDatabase made = bytes != null ? OpenState(bytes, length, stop) : ParseState(text);
            made._filename = _filename;
            made._originalFileName = _originalFileName;
            said = told.AsReadOnly();
            GeometryHelperLog.Info(
                "DxfDatabase: converted a drawing of R12 to "
                    + made.Version
                    + (told.Count == 0 ? "." : ": " + string.Join(" ", told))
            );
            return made;
        }
    }
}
