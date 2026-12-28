using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    /// <content>
    /// The records of the text styles and dimension styles of an external reference, grid|TXT, as AutoCAD 2021 makes them when
    /// it attaches, opens or reloads one (flags 16 and 32), for the program that reads the drawing referenced.
    /// </content>
    public sealed partial class DxfDatabase
    {
        private static readonly string[] StyleTables = { "STYLE", "DIMSTYLE" };

        /// <summary>
        /// Gives this drawing a record grid|NAME of every text style and dimension style of a drawing referenced, flags 48, as
        /// AutoCAD 2021 gives it them, used or not; those it has of the drawing referenced are resolved, those the reference no
        /// longer holds are taken out, or flagged 16 where something is written in them. A record made here is written to a
        /// file only where something uses it, and takes the reference's values anew each time; one read from a file keeps the
        /// drawing's own values under VISRETAIN 1. A record grid|NAME of the drawing's own, its flag 16 not set, is left.
        /// </summary>
        /// <param name="referenced">The drawing the reference names.</param>
        /// <param name="xref">The name of the reference.</param>
        /// <param name="write">Whether to change the drawing; false only says whether anything would change.</param>
        /// <returns>Whether anything changes.</returns>
        internal bool BringReferenceStyles(DxfDatabase referenced, string xref, bool write) =>
            File.BringReferenceStyles(
                new[] { new KeyValuePair<string, DxfFile>(xref, referenced.File) },
                Visretain,
                write
            );

        /// <summary>
        /// As <see cref="BringReferenceStyles(DxfDatabase, string, bool)"/> for several references at once, as on opening a
        /// drawing: its own records are read once for all of them.
        /// </summary>
        /// <param name="references">Each reference's name with the drawing it names, in the order their records are written in.</param>
        internal bool BringReferenceStyles(IEnumerable<KeyValuePair<string, DxfDatabase>> references) =>
            File.BringReferenceStyles(
                references.Select(r => new KeyValuePair<string, DxfFile>(r.Key, r.Value.File)).ToList(),
                Visretain,
                true
            );

        /// <summary>
        /// Takes out the text styles and dimension styles of an external reference unloaded or gone, those something uses kept
        /// flagged 16, as AutoCAD 2021 keeps a used one (grid|TXT under a text of the drawing: 70 of 16).
        /// </summary>
        /// <param name="xref">The name of the reference.</param>
        /// <param name="write">Whether to change the drawing.</param>
        /// <returns>Whether anything changes.</returns>
        internal bool DropReferenceStyles(string xref, bool write) =>
            File.DropStyles(File.DependentStyles(xref + "|"), write);

        /// <summary>
        /// Whether a record of a text style or dimension style is one <see cref="BringReferenceStyles(DxfDatabase, string, bool)"/> made, written only
        /// where something uses it.
        /// </summary>
        /// <param name="record">The record, of this drawing.</param>
        internal bool IsWrittenWhereUsed(DxfSymbolTableRecord record) => File.IsUnfiled(record.Item);

        /// <summary>
        /// The names of the dimension styles <see cref="BringReferenceStyles(DxfDatabase, string, bool)"/> made that a dimension, leader or tolerance of
        /// the drawing names, in the order of the table: AutoCAD 2021 opens no DXF with a record of one, so what writes the
        /// drawing binds them first.
        /// </summary>
        internal List<string> UsedReferenceDimStyles()
        {
            HashSet<DxfItem> unused = File.UnusedUnfiled();
            return File.TableItems("DIMSTYLE")
                .Where(item => File.IsUnfiled(item) && !unused.Contains(item))
                .Select(item => DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty))
                .Where(name => name.IndexOf('|') >= 0)
                .ToList();
        }

        // The text and dimensions written in a style of a reference being detached go to Standard, as AutoCAD 2021 leaves a text
        // of the drawing in no style of the reference's once it is detached.
        private void LetGoOfStyles(string prefix)
        {
            var styles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dimensions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string table in StyleTables)
            {
                foreach (DxfItem item in File.TableItems(table))
                {
                    if (IsBroughtBy(item, prefix))
                    {
                        (table == "STYLE" ? styles : dimensions)[
                            DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty)
                        ] = "Standard";
                    }
                }
            }

            if (styles.Count > 0)
            {
                File.Rename(new[] { "ENTITIES", "BLOCKS", "OBJECTS" }, DxfTextStyleTableRecord.NamesStyle, -1, styles);
                PointAtStandard(styles.Keys);
            }

            if (dimensions.Count > 0)
            {
                File.Rename(new[] { "ENTITIES", "BLOCKS" }, DxfDimStyleTableRecord.NamesDimStyle, -1, dimensions);
            }
        }

        // What points at a text style taken out by handle (a dimension style's 340, a multileader style's 342, a multileader,
        // the override of a dimension) is pointed at Standard, or it would point at nothing once the records are gone.
        private void PointAtStandard(ICollection<string> names)
        {
            string standard = null;
            var handles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var gone = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

            foreach (DxfItem item in File.TableItems("STYLE"))
            {
                string name = DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty);

                if (string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase))
                {
                    standard = File.HandleOf(item);
                }
            }

            if (standard == null)
            {
                return;
            }

            foreach (DxfItem item in File.TableItems("STYLE"))
            {
                if (
                    gone.Contains(DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty))
                    && File.HandleOf(item) is string handle
                )
                {
                    handles[handle] = standard;
                }
            }

            File.Rename(
                new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" },
                (type, code) => code >= 340 && code <= 349,
                1005,
                handles
            );
        }

        // A dimension style made of a reference's is not in the list at the head of its table; renamed into the drawing's own, it
        // is listed as any other.
        private void ListBound(IEnumerable<string> names)
        {
            var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var handles = new List<string>();

            foreach (DxfItem item in File.TableItems("DIMSTYLE"))
            {
                if (File.IsUnfiled(item) && wanted.Contains(DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty)))
                {
                    handles.Add(File.HandleOf(item));
                }
            }

            if (handles.Count > 0)
            {
                DxfDimStyleTable.ListHandles(File, handles, true);
            }
        }
    }
}
