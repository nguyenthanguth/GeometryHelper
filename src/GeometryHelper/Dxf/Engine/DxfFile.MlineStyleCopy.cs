using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // The styles of multilines of another drawing that differ from the styles of the same name here.
    internal sealed partial class DxfFile
    {
        private const string MlineStyleDictionary = "ACAD_MLINESTYLE";

        /// <summary>
        /// What one copy from another drawing has brought of its styles of multilines, kept while the copy lasts, so that two
        /// MLINEs of one style there name one style here; null at any other time, when a style of the name here is taken for it.
        /// </summary>
        internal MlineStyleCopies MlineStyles { get; set; }

        internal sealed class MlineStyleCopies
        {
            internal MlineStyleCopies(bool inserting)
            {
                Inserting = inserting;
            }

            /// <summary>
            /// Whether the copy is AutoCAD's <c>Database.Insert</c> (or INSERT of a drawing), which keeps this drawing's STANDARD;
            /// its <c>WblockCloneObjects</c> and -XREF Insert bring a STANDARD that differs as STANDARD1.
            /// </summary>
            internal bool Inserting { get; }

            /// <summary>The name here of each style of the other drawing met.</summary>
            internal Dictionary<DxfItem, string> Names { get; } = new Dictionary<DxfItem, string>();
        }

        /// <summary>
        /// Brings every style of multilines of a drawing inserted, used or not, in the order of their names, as AutoCAD 2021's
        /// Insert does before any entity.
        /// </summary>
        internal void InsertMlineStyles(DxfFile origin)
        {
            if (
                !(origin.Database?.NamedObjectsDictionary is DxfDBDictionary root)
                || !root.Contains(MlineStyleDictionary)
            )
            {
                return;
            }

            if (!(root.GetAt(MlineStyleDictionary) is DxfDBDictionary styles))
            {
                return;
            }

            var entries = new List<KeyValuePair<string, DxfItem>>();

            foreach (DxfDBDictionaryEntry entry in styles)
            {
                if (entry.Value?.Item != null)
                {
                    entries.Add(new KeyValuePair<string, DxfItem>(entry.Key, entry.Value.Item));
                }
            }

            // The names of a dictionary are each there once, letters of either case the same: no two compare alike.
            entries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Key, b.Key));

            foreach (KeyValuePair<string, DxfItem> entry in entries)
            {
                BringDefinition(origin, MlineStyleDictionary, entry.Key, entry.Value);
            }
        }

        /// <summary>
        /// The name a style of multilines of another drawing is to stand under here: its own where this drawing has none of the
        /// name, or one that draws alike; else the name with the first number from 1 that is free, ST1 coming as ST11, or ST12
        /// where ST11 is taken, whatever ST11 draws.
        /// </summary>
        private string MlineStyleNameHere(DxfDBDictionary styles, string name, DxfItem definition)
        {
            if (MlineStyles.Names.TryGetValue(definition, out string made))
            {
                return made;
            }

            if (
                !styles.Contains(name)
                || (MlineStyles.Inserting && string.Equals(name, "STANDARD", StringComparison.OrdinalIgnoreCase))
                || !(styles.GetAt(name) is DxfMlineStyle ours)
                || !(DxfDBObject.OfObject(definition) is DxfMlineStyle theirs)
                || DrawAlike(ours, theirs)
            )
            {
                return name;
            }

            for (int n = 1; ; n++)
            {
                string candidate = theirs.Name + n.ToString(CultureInfo.InvariantCulture);

                if (!styles.Contains(candidate))
                {
                    return candidate;
                }
            }
        }

        /// <summary>
        /// Whether two styles of multilines draw alike, as AutoCAD 2021 compares them: the fill, the caps and joints, the angles
        /// of the ends and each element's offset, colour and linetype; the description is not compared.
        /// </summary>
        private static bool DrawAlike(DxfMlineStyle a, DxfMlineStyle b)
        {
            const double Alike = 1e-9;

            if (
                a.Filled != b.Filled
                || a.ShowMiters != b.ShowMiters
                || a.StartSquareCap != b.StartSquareCap
                || a.StartInnerArcs != b.StartInnerArcs
                || a.StartRoundCap != b.StartRoundCap
                || a.EndSquareCap != b.EndSquareCap
                || a.EndInnerArcs != b.EndInnerArcs
                || a.EndRoundCap != b.EndRoundCap
                || !a.FillColor.Equals(b.FillColor)
                || Math.Abs(a.StartAngle - b.StartAngle) > Alike
                || Math.Abs(a.EndAngle - b.EndAngle) > Alike
            )
            {
                return false;
            }

            IReadOnlyList<DxfMlineStyleElement> ours = a.Elements;
            IReadOnlyList<DxfMlineStyleElement> theirs = b.Elements;

            if (ours.Count != theirs.Count)
            {
                return false;
            }

            for (int i = 0; i < ours.Count; i++)
            {
                if (
                    Math.Abs(ours[i].Offset - theirs[i].Offset) > Alike
                    || !ours[i].Color.Equals(theirs[i].Color)
                    || !string.Equals(ours[i].Linetype, theirs[i].Linetype, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The style an MLINE of another drawing is drawn by here, where that comes under another name: its handle and its name
        /// as the MLINE is to write them; both null where the MLINE is drawn by the style of its own name.
        /// </summary>
        private void RenamedMlineStyle(
            DxfFile origin,
            Rec record,
            List<Pair> pairs,
            int data,
            out string handle,
            out string name
        )
        {
            handle = null;
            name = null;

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code != 340)
                {
                    continue;
                }

                string pointer = origin.Text(record, pairs[i]).Trim();

                if (
                    TryHex(pointer, out ulong key)
                    && key != 0
                    && NamedPathIn(origin, key, out string dictionary, out string entry)
                    && string.Equals(dictionary, MlineStyleDictionary, StringComparison.OrdinalIgnoreCase)
                    && origin.ObjectItem(pointer) is DxfItem definition
                )
                {
                    string made = BringDefinition(origin, MlineStyleDictionary, entry, definition);

                    if (
                        made != null
                        && !string.Equals(MlineStyles.Names[definition], entry, StringComparison.OrdinalIgnoreCase)
                        && ObjectItem(made) is DxfItem style
                    )
                    {
                        handle = made;
                        name = ValueOf(style, 2);
                    }
                }

                return;
            }
        }
    }
}
