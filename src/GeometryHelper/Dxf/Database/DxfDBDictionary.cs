using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An entry of a <see cref="DxfDBDictionary"/>, as AutoCAD's <c>DBDictionaryEntry</c>: its name and the object it names.
    /// </summary>
    public readonly struct DxfDBDictionaryEntry
    {
        /// <summary>
        /// Initializes an entry, as AutoCAD's <c>DBDictionaryEntry(key, value)</c>.
        /// </summary>
        /// <param name="key">The name of the entry.</param>
        /// <param name="value">The object it names.</param>
        public DxfDBDictionaryEntry(string key, DxfDBObject value)
        {
            Key = key;
            Value = value;
        }

        /// <summary>Gets the name of the entry (group 3), as AutoCAD's <c>Key</c>, the spaces around it taken off.</summary>
        public string Key { get; }

        /// <summary>
        /// Gets the object the entry names (group 350 or 360), as AutoCAD's <c>Value</c> gives its id: a <see cref="DxfDBDictionary"/>
        /// for a DICTIONARY, a <see cref="DxfDBObject"/> of its handle, owner and extended data for a type the library has no class
        /// for yet; null where the file has no object of the handle.
        /// </summary>
        public DxfDBObject Value { get; }

        /// <summary>Gives the entry as a line for debugging: its name and its object.</summary>
        /// <returns>The line, such as <c>GH_DATA DICTIONARY 2F</c>.</returns>
        public override string ToString() => Key + " " + (Value == null ? "(none)" : Value.ToString());
    }

    /// <summary>
    /// A dictionary of a DXF file, as AutoCAD's <c>DBDictionary</c>: a DICTIONARY of the OBJECTS section, its entries each a name
    /// and the object it names, found by name, letters of either case the same, as AutoCAD finds one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The extension dictionary an entity is given by <see cref="DxfDBObject.CreateExtensionDictionary"/> is one, reached by
    /// <see cref="DxfDBObject.ExtensionDictionary"/>: <c>line.ExtensionDictionary.SetAt("GH_DATA", new DxfDBDictionary())</c>
    /// adds a dictionary named GH_DATA to it, owned by it, as AutoCAD writes one: its handle above every handle of the file, its
    /// owner as its reactor and its owner (330), the marker AcDbDictionary and its cloning (281 of 1); the entry is written
    /// last among those of the owner, its name as a 3 and the new dictionary's handle as a 350, a 360 where the owner owns its
    /// entries hard (280 of 1), as an extension dictionary does.
    /// </para>
    /// <para>
    /// A dictionary holds objects of the library's classes as they come: a <see cref="DxfDBDictionary"/>, a
    /// <see cref="DxfXrecord"/>, a <see cref="DxfGroup"/>, a <see cref="DxfLayout"/>, a <see cref="DxfPlotSettings"/>, a
    /// <see cref="DxfField"/>, which <see cref="DxfDBObject.SetField(DxfField)"/> adds, or a <see cref="DxfDataLink"/>, read only; the
    /// other objects of the OBJECTS section, as a MATERIAL, are read as they are. The drawing's own dictionaries are reached
    /// from <see cref="DxfDatabase.NamedObjectsDictionary"/>, <see cref="DxfDatabase.GroupDictionary"/>,
    /// <see cref="DxfDatabase.LayoutDictionary"/> and the others of the database.
    /// </para>
    /// <para>
    /// An entry is taken out of the record when its object is erased, so there are no erased entries to walk: AutoCAD's
    /// <c>IncludingErased</c> has nothing to add here.
    /// </para>
    /// </remarks>
    public sealed class DxfDBDictionary : DxfDBObject, IEnumerable<DxfDBDictionaryEntry>
    {
        // The groups of AcDbDictionary in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(new[] { 100, 280, 281, 3, 350, 360 });

        private static readonly int[] EntryCodes = { 3, 350, 360 };

        private bool _madeHard;

        // The entries as the record last read gave them, found by name and by handle without reading the record again.
        private Index _index;

        // The record as this dictionary last wrote its entries into it: each entry its two groups as Write writes them, the
        // entries one after the other, so that one entry is put in, set or taken out by splicing its own bytes.
        private DxfFile.Rec _written;

        /// <summary>
        /// Initializes a dictionary made in code, empty, to be added to another by <see cref="SetAt"/>, as AutoCAD's
        /// <c>DBDictionary()</c> is.
        /// </summary>
        public DxfDBDictionary() { }

        internal DxfDBDictionary(DxfItem item)
            : base(item) { }

        /// <summary>Gets how many entries the dictionary has, as AutoCAD's <c>Count</c>; nought for one made in code.</summary>
        public int Count => Item == null ? 0 : Indexed().Nodes.Count;

        /// <summary>
        /// Gets or sets the object of an entry, as AutoCAD's indexer: <see cref="GetAt"/> and <see cref="SetAt"/>.
        /// </summary>
        /// <param name="key">The name of the entry, letters of either case the same.</param>
        /// <returns>The object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name or the object set is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the dictionary has no entry of the name.</exception>
        public DxfDBObject this[string key]
        {
            get => GetAt(key);
            set => SetAt(key, value);
        }

        /// <summary>Gets whether the dictionary has an entry of a name, as AutoCAD's <c>Contains</c>, letters of either case the same.</summary>
        /// <param name="entryName">The name.</param>
        /// <returns>Whether it has one.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        public bool Contains(string entryName) => Find(entryName) != null;

        /// <summary>Gets whether an entry of the dictionary names an object, as AutoCAD's <c>Contains</c> of an id: by its handle.</summary>
        /// <param name="value">The object.</param>
        /// <returns>Whether one does.</returns>
        public bool Contains(DxfDBObject value) =>
            value?.Item != null
            && Item != null
            && ReferenceEquals(value.Item.File, Item.File)
            && value.Handle != null
            && Indexed().ByHandle.ContainsKey(value.Handle);

        /// <summary>
        /// Gets the object an entry names, as AutoCAD's <c>GetAt</c> gives its id.
        /// </summary>
        /// <param name="entryName">The name of the entry, letters of either case the same.</param>
        /// <returns>The object; null where the file has no object of the entry's handle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the dictionary has no entry of the name, as AutoCAD answers eKeyNotFound.</exception>
        public DxfDBObject GetAt(string entryName)
        {
            Node found = Find(entryName);

            if (found == null)
            {
                throw new KeyNotFoundException("The dictionary has no entry named " + entryName + ".");
            }

            return ObjectOf(found.Handle);
        }

        /// <summary>
        /// Gets the name of the entry that names an object, as AutoCAD's <c>NameAt</c>.
        /// </summary>
        /// <param name="value">The object.</param>
        /// <returns>The name of its entry.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the object is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when no entry names it.</exception>
        public string NameAt(DxfDBObject value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return NameOf(value)
                ?? throw new KeyNotFoundException("No entry of the dictionary names the object " + value + ".");
        }

        /// <summary>
        /// Adds an object under a name, as AutoCAD's <c>SetAt</c>: an object made in code written into the file as the
        /// dictionary's own, last among its entries, as AutoCAD writes it; where the name has an entry already, the object it
        /// named is erased, with what it owns, and the entry names the new one, as AutoCAD replaces it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A <see cref="DxfDBDictionary"/>, a <see cref="DxfXrecord"/> with its data and a <see cref="DxfGroup"/> with its
        /// description are added: <c>db.GroupDictionary.SetAt("BEAMS", new DxfGroup("Beams of grid A", true))</c> adds the group
        /// BEAMS, empty until entities are appended to it. A group added under the name <c>*</c> is anonymous, as AutoCAD names
        /// one: it is given the first name <c>*A1</c>, <c>*A2</c> and on the dictionary has not. A <see cref="DxfTableStyle"/> is
        /// written with every group AutoCAD writes of one: <c>db.TableStyleDictionary.SetAt("GH_SCHEDULE", new DxfTableStyle())</c>
        /// adds a style of AutoCAD's Standard in millimetres. A <see cref="DxfMLeaderStyle"/> is written with every group AutoCAD
        /// 2021 holds of one, its class listed and counted in CLASSES: <c>db.MLeaderStyleDictionary.SetAt("GH_NOTES", new
        /// DxfMLeaderStyle { TextHeight = 2.5, ArrowSize = 2.5 })</c> adds a style of words and arrows 2.5 high.
        /// A <see cref="DxfPlotSettings"/> is a named page setup: <c>db.PlotSettingsDictionary.SetAt("A3 plan", new DxfPlotSettings())</c>
        /// adds one of an ISO A3 sheet and no plotter, named by its entry, with its class PLOTSETTINGS listed and counted in CLASSES;
        /// set it, or copy a layout's settings into it (<see cref="DxfPlotSettings.CopyFrom"/>), once it is added.
        /// </para>
        /// <para>
        /// The entries are found by name without reading the record again, and the new one is put into the record's bytes as
        /// they stand, so that an entry added costs only a copy of the record: 2 000 XRECORDs added one by one to one dictionary
        /// take 0.02 s, and 10 000 take 1.1 s.
        /// </para>
        /// </remarks>
        /// <param name="searchKey">The name, letters of either case the same as an entry's.</param>
        /// <param name="newValue">The object, made in code and in no file yet.</param>
        /// <exception cref="ArgumentNullException">Thrown when the name or the object is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name is empty or has a control character in it, or the object is
        /// in a file already or of a class the library does not add: a <see cref="DxfLayout"/>, whose place is the layout dictionary, or one of no class of its own; or
        /// it is a <see cref="DxfRasterImageDef"/> and the name has an entry, as AutoCAD 2021's <c>SetAt</c> erases the
        /// definition there and leaves the images that show it out of the file it writes: add it under the name
        /// <see cref="DxfRasterImageDef.SuggestName"/> gives.</exception>
        /// <exception cref="InvalidOperationException">Thrown when this dictionary is in no file, or is erased.</exception>
        public void SetAt(string searchKey, DxfDBObject newValue)
        {
            CheckKey(searchKey, nameof(searchKey));

            if (newValue == null)
            {
                throw new ArgumentNullException(nameof(newValue));
            }

            if (newValue.Item != null)
            {
                throw new ArgumentException(
                    "A dictionary takes an object made in code and in no file yet: the " + newValue + " is in one.",
                    nameof(newValue)
                );
            }

            switch (newValue)
            {
                case DxfDBDictionary dictionary:
                    bool hard = dictionary._madeHard;
                    newValue.Bind(Add(searchKey, "DICTIONARY", b =>
                        {
                            b.Group(100, "AcDbDictionary");

                            if (hard)
                            {
                                b.Group(280, "1");
                            }

                            b.Group(281, "1");
                        }));
                    break;
                case DxfXrecord xrecord:
                    bool flagged = Resident().Supports(1015);
                    newValue.Bind(Add(searchKey, "XRECORD", b =>
                        {
                            b.Group(100, "AcDbXrecord");

                            if (flagged)
                            {
                                b.Group(280, "1");
                            }

                            foreach (DxfTypedValue group in xrecord.MadeData)
                            {
                                b.Group(group.TypeCode, group.Value);
                            }
                        }));
                    break;
                case DxfGroup group:
                    bool anonymous = searchKey.Trim() == "*" || group.MadeAnonymous;
                    string key = anonymous ? AnonymousName() : searchKey;
                    newValue.Bind(Add(key, "GROUP", b =>
                        {
                            b.Group(100, "AcDbGroup");
                            b.Group(300, group.MadeDescription);
                            b.Group(70, anonymous ? "1" : "0");
                            b.Group(71, group.MadeSelectable ? "1" : "0");
                        }));
                    break;
                case DxfRasterImageDef definition:
                    DxfFile file = Resident();
                    file.Requires(1014, "images", "R14 (AC1014)");

                    // AutoCAD's SetAt erases the definition there, and the images that show it are not in the file it writes.
                    if (Find(searchKey) != null)
                    {
                        throw new ArgumentException(
                            "The dictionary has an entry "
                                + searchKey.Trim()
                                + " already, an IMAGEDEF its images show: add the new one under the name DxfRasterImageDef.SuggestName gives.",
                            nameof(searchKey)
                        );
                    }

                    IReadOnlyList<KeyValuePair<int, string>> made = definition.MadeGroups;
                    newValue.Bind(Add(searchKey, "IMAGEDEF", b =>
                        {
                            b.Group(100, "AcDbRasterImageDef");

                            foreach (KeyValuePair<int, string> pair in made)
                            {
                                b.Group(pair.Key, pair.Value);
                            }
                        }));
                    file.ImageDefWritten();
                    break;
                case DxfPdfDefinition pdfDefinition:
                    DxfFile pdfFile = Resident();
                    pdfFile.Requires(1024, "PDF underlays", "R2010 (AC1024)");

                    if (Find(searchKey) != null)
                    {
                        throw new ArgumentException(
                            "The dictionary has an entry "
                                + searchKey.Trim()
                                + " already, a PDFDEFINITION its underlays show: add the new one under the name DxfPdfDefinition.SuggestName gives.",
                            nameof(searchKey)
                        );
                    }

                    IReadOnlyList<KeyValuePair<int, string>> pdfMade = pdfDefinition.MadeGroups;
                    newValue.Bind(Add(searchKey, "PDFDEFINITION", b =>
                        {
                            b.Group(100, "AcDbUnderlayDefinition");

                            foreach (KeyValuePair<int, string> pair in pdfMade)
                            {
                                b.Group(pair.Key, pair.Value);
                            }
                        }));
                    pdfFile.AddClass("PDFDEFINITION", "AcDbPdfDefinition", 1153, "ObjectDBX Classes", 1);
                    pdfFile.CountClass("PDFDEFINITION");
                    break;
                case DxfPlotSettings plotSettings when !(plotSettings is DxfLayout):
                    DxfFile planned = Resident();
                    bool shaded = planned.Supports(1018);
                    string pageSetupName = searchKey.Trim();
                    newValue.Bind(Add(searchKey, "PLOTSETTINGS", b =>
                        {
                            // A page setup as a new layout is, an ISO A3 sheet on its side and no plotter, as AutoCAD writes it.
                            b.Group(100, "AcDbPlotSettings");
                            b.Group(1, pageSetupName);
                            b.Group(2, "none_device");
                            b.Group(4, "ISO_A3_(420.00_x_297.00_MM)");
                            b.Group(6, string.Empty);
                            b.Group(40, "7.5");
                            b.Group(41, "20.0");
                            b.Group(42, "7.5");
                            b.Group(43, "20.0");
                            b.Group(44, "420.0");
                            b.Group(45, "297.0");

                            foreach (int code in new[] { 46, 47, 48, 49, 140, 141 })
                            {
                                b.Group(code, "0.0");
                            }

                            b.Group(142, "1.0");
                            b.Group(143, "1.0");
                            b.Group(70, "688");
                            b.Group(72, "1");
                            b.Group(73, "0");
                            b.Group(74, "5");
                            b.Group(7, string.Empty);
                            b.Group(75, "16");

                            if (shaded)
                            {
                                b.Group(76, "0");
                                b.Group(77, "2");
                                b.Group(78, "300");
                            }

                            b.Group(147, "1.0");
                            b.Group(148, "0.0");
                            b.Group(149, "0.0");
                        }));

                    // Listed and counted in CLASSES, as AutoCAD 2021 lists it and passes over a class it counts 0.
                    planned.AddClass("PLOTSETTINGS", "AcDbPlotSettings", 0);
                    planned.CountClass("PLOTSETTINGS");
                    break;
                case DxfTableStyle style:
                    DxfFile styled = Resident();
                    List<KeyValuePair<int, string>> written = style.MadeGroups(styled.Supports(1021));
                    newValue.Bind(Add(searchKey, "TABLESTYLE", b =>
                        {
                            b.Group(100, "AcDbTableStyle");

                            foreach (KeyValuePair<int, string> pair in written)
                            {
                                b.Group(pair.Key, pair.Value);
                            }
                        }));

                    // Listed and counted in CLASSES, as AutoCAD 2021 discards a drawing missing TABLESTYLE in CLASSES.
                    styled.AddClass("TABLESTYLE", "AcDbTableStyle", 4095);
                    styled.CountClass("TABLESTYLE");
                    break;
                case DxfMLeaderStyle mleaderStyle:
                    DxfFile leadered = Resident();
                    List<KeyValuePair<int, string>> held = mleaderStyle.MadeGroups(leadered.Database);
                    newValue.Bind(Add(searchKey, "MLEADERSTYLE", b =>
                        {
                            b.Group(100, "AcDbMLeaderStyle");

                            foreach (KeyValuePair<int, string> pair in held)
                            {
                                b.Group(pair.Key, pair.Value);
                            }
                        }));

                    // Listed and counted in CLASSES, as AutoCAD 2021 passes over every object of a class it counts 0.
                    leadered.AddClass("MLEADERSTYLE", "AcDbMLeaderStyle", 4095, "ACDB_MLEADERSTYLE_CLASS");
                    leadered.CountClass("MLEADERSTYLE");
                    break;
                default:
                    throw new ArgumentException(
                        "A dictionary takes a DxfDBDictionary, a DxfXrecord, a DxfGroup, a DxfRasterImageDef, a DxfTableStyle, a DxfMLeaderStyle or a DxfPlotSettings made in code: a "
                            + newValue.GetType().Name
                            + " is not added.",
                        nameof(newValue)
                    );
            }
        }

        /// <summary>
        /// Gets or sets whether the dictionary owns its entries hard (group 280 of 1), as AutoCAD's <c>TreatElementsAsHard</c>:
        /// an extension dictionary does; a hard owner names its entries by groups 360, a soft one by 350. False where the record
        /// gives none.
        /// </summary>
        /// <value>Set, the flag written and every entry named anew by the code it gives; the flag the dictionary has changes nothing.</value>
        /// <exception cref="InvalidOperationException">Thrown when the dictionary is erased.</exception>
        public bool TreatElementsAsHard
        {
            get
            {
                if (Item == null)
                {
                    return _madeHard;
                }

                return Item.File.ValueOf(Item, 280)?.Trim() == "1";
            }
            set
            {
                if (value == TreatElementsAsHard)
                {
                    return;
                }

                if (Item == null)
                {
                    _madeHard = value;
                    return;
                }

                DxfFile file = Resident();
                List<Entry> entries = Entries();
                file.SetValues(Item, new[] { new KeyValuePair<int, string>(280, value ? "1" : "0") }, Order, false);

                for (int i = 0; i < entries.Count; i++)
                {
                    entries[i] = new Entry(entries[i].Key, entries[i].Handle, 0);
                }

                Write(entries);
            }
        }

        /// <summary>
        /// Copies the entries into an array from an index on, as AutoCAD's <c>CopyTo</c>, in the order of the record.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <param name="index">Where in the array the first entry goes.</param>
        /// <exception cref="ArgumentNullException">Thrown when the array is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is below nought.</exception>
        /// <exception cref="ArgumentException">Thrown when the array has no room for every entry from the index on.</exception>
        public void CopyTo(DxfDBDictionaryEntry[] array, int index)
        {
            if (array == null)
            {
                throw new ArgumentNullException(nameof(array));
            }

            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The index is nought or more.");
            }

            var entries = new List<DxfDBDictionaryEntry>(this);

            if (array.Length - index < entries.Count)
            {
                throw new ArgumentException(
                    "The array has room for "
                        + Math.Max(0, array.Length - index).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " entries from the index on, and the dictionary has "
                        + entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ".",
                    nameof(array)
                );
            }

            entries.CopyTo(array, index);
        }

        /// <summary>The first name <c>*A1</c>, <c>*A2</c> and on the dictionary has no entry of, as AutoCAD names an anonymous group.</summary>
        internal string AnonymousName()
        {
            // From the first name not known to be taken, not from *A1 each time: 400 anonymous groups added one by one took 5.9 s so.
            Index index = Item == null ? null : Indexed();

            for (int n = index?.Anonymous ?? 1; ; n++)
            {
                string key = "*A" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);

                if (Find(key) == null)
                {
                    if (index != null)
                    {
                        index.Anonymous = n;
                    }

                    return key;
                }
            }
        }

        /// <summary>
        /// Erases an object of the OBJECTS section, as AutoCAD erases one: the entry of the dictionary that owns it taken out with
        /// it, as <see cref="Remove(string)"/> takes one out; an object no dictionary names taken out alone.
        /// </summary>
        internal static void EraseFromOwner(DxfDBObject value, DxfFile file)
        {
            DxfItem owner = file.ObjectItem(value.OwnerHandle);

            if (owner != null && OfObject(owner) is DxfDBDictionary dictionary && dictionary.Contains(value))
            {
                dictionary.Remove(dictionary.NameAt(value));
                return;
            }

            file.RemoveRecord(value.Item);
        }

        /// <summary>Renames the entry that names an object, where the dictionary has one; for the name of a group or a layout set on the object.</summary>
        internal void Rename(DxfDBObject value, string newName) => SetName(NameAt(value), newName);

        /// <summary>The name of the entry that names an object, as <see cref="NameAt"/>; null where no entry names it.</summary>
        internal string NameOf(DxfDBObject value) =>
            value?.Item != null
            && Item != null
            && ReferenceEquals(value.Item.File, Item.File)
            && value.Handle != null
            && Indexed().ByHandle.TryGetValue(value.Handle, out List<Node> named)
                ? named[0].Name
                : null;

        /// <summary>
        /// Adds an object of a type, owned by the dictionary, under a name: its record written as <see cref="DxfFile.AddObject"/>
        /// writes one, then the entry, last, or in the place of the entry of the name, whose object is erased.
        /// </summary>
        internal DxfItem Add(string searchKey, string type, Action<DxfFile.Builder> groups) =>
            Add(searchKey, type, groups, false);

        /// <summary>Adds an entry under a name the dictionary has none of, last, for an object written already.</summary>
        internal void AddEntry(string searchKey, string handle) => Append(Indexed(), searchKey.Trim(), handle);

        // Writes a new entry last: its own bytes spliced in where the record allows, so that 2 000 entries added one after
        // another are not each the writing of every one before; else every entry written anew.
        private void Append(Index index, string key, string handle)
        {
            // A name of letters beyond ASCII is written in the file's code page, and read back as the record reads it.
            if (Spliceable(index) && Ascii(key))
            {
                int code = index.Hard ? 360 : 350;
                int end = index.Start + index.Length;
                index.Add(key, handle, code, Splice(index, end, end, key, code, handle));
                return;
            }

            List<Entry> entries = index.Entries();
            entries.Add(new Entry(key, handle, 0));
            Write(entries);
        }

        /// <summary>
        /// The handle the first entry of a name as written names (its escapes unread, the spaces around it taken off, letters
        /// of either case the same), as the file's records are compared; null where there is none.
        /// </summary>
        internal string HandleOfWritten(string written)
        {
            if (Item != null && Indexed().ByName.TryGetValue(DxfReader.NameOf(written).Trim(), out List<Node> named))
            {
                foreach (Node node in named)
                {
                    if (string.Equals(node.Key.Trim(), written, StringComparison.OrdinalIgnoreCase))
                    {
                        return node.Handle;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Renames several entries at once, as <see cref="SetName"/> renames each, the record written once: each pair the name an
        /// entry has and its new one, which no other entry has nor is given. Not for groups, whose 70 <see cref="SetName"/> sets.
        /// </summary>
        internal void SetNames(IReadOnlyList<KeyValuePair<string, string>> renames)
        {
            if (renames.Count == 0)
            {
                return;
            }

            Resident();
            Index index = Indexed();
            List<Entry> entries = index.Entries();
            var places = new Dictionary<Node, int>(index.Nodes.Count);

            for (int i = 0; i < index.Nodes.Count; i++)
            {
                places[index.Nodes[i]] = i;
            }

            foreach (KeyValuePair<string, string> rename in renames)
            {
                CheckKey(rename.Value, nameof(renames));
                int at = places[Find(rename.Key)];
                entries[at] = new Entry(rename.Value.Trim(), entries[at].Handle, entries[at].Code);
            }

            Write(entries);
        }

        /// <summary>
        /// <c>Add</c> with a new entry put where AutoCAD 2021 keeps it, among
        /// the entries ordered by name (letters of either case the same, compared as the lower-case letters: "_a" before "a",
        /// "10" before "9", "AcDbX" before "GH_Y", probed in its console on an extension dictionary of 18 names): before the first
        /// entry whose name comes after it, last where none does. An entry of the name is replaced in its place, as <c>Add</c>
        /// does.
        /// </summary>
        internal DxfItem AddSorted(string searchKey, string type, Action<DxfFile.Builder> groups) =>
            Add(searchKey, type, groups, true);

        private DxfItem Add(string searchKey, string type, Action<DxfFile.Builder> groups, bool sorted)
        {
            DxfFile file = Resident();
            Index index = Indexed();
            Node found = Find(searchKey);

            // The handle is read from the whole record, which every entry written makes longer, and is the same while the index is.
            index.Owner = index.Owner ?? Handle;
            DxfItem made = file.AddObject(type, index.Owner, groups);

            if (found != null)
            {
                DxfItem old = file.ObjectItem(found.Handle);

                if (old != null)
                {
                    EraseOwned(file, old);
                }

                if (Spliceable(index))
                {
                    int from = index.Offset(found, out int at);
                    index.Put(
                        at,
                        made.Handle,
                        Splice(index, from, from + found.Length, found.Key, found.Code, made.Handle)
                    );
                    return made;
                }

                List<Entry> entries = index.Entries();
                int place = index.Nodes.IndexOf(found);
                entries[place] = new Entry(found.Key, made.Handle, found.Code);
                Write(entries);
            }
            else
            {
                string key = searchKey.Trim();
                int place = sorted ? PlaceOf(index, key) : index.Nodes.Count;

                if (place == index.Nodes.Count)
                {
                    Append(index, key, made.Handle);
                    return made;
                }

                List<Entry> entries = index.Entries();
                entries.Insert(place, new Entry(key, made.Handle, 0));
                Write(entries);
            }

            return made;
        }

        /// <summary>The place a new entry of a name takes among the entries ordered by name, as <see cref="AddSorted"/> puts it: that of the first whose name comes after it.</summary>
        private static int PlaceOf(Index index, string key)
        {
            string folded = DxfReader.NameOf(key).ToLowerInvariant();

            for (int i = 0; i < index.Nodes.Count; i++)
            {
                if (string.CompareOrdinal(index.Nodes[i].Name.ToLowerInvariant(), folded) > 0)
                {
                    return i;
                }
            }

            return index.Nodes.Count;
        }

        /// <summary>
        /// Takes out the entry of a name, as AutoCAD's <c>Remove</c>, and erases the object it names with what that owns, as an
        /// object of a DXF file is owned by something.
        /// </summary>
        /// <param name="key">The name, letters of either case the same.</param>
        /// <returns>The object, erased; null where the file had no object of the entry's handle.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the dictionary has no entry of the name.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the dictionary is erased.</exception>
        public DxfDBObject Remove(string key)
        {
            Node found = Find(key);

            if (found == null)
            {
                throw new KeyNotFoundException("The dictionary has no entry named " + key + ".");
            }

            DxfFile file = Resident();
            Index index = Indexed();
            DxfDBObject value = ObjectOf(found.Handle);

            if (Spliceable(index))
            {
                int from = index.Offset(found, out int at);
                Splice(index, from, from + found.Length, null, 0, null);
                index.RemoveAt(at);
            }
            else
            {
                List<Entry> entries = index.Entries();
                entries.RemoveAt(index.Nodes.IndexOf(found));
                Write(entries);
            }

            if (value?.Item != null && !value.IsErased)
            {
                file.NoteErasedEntry(value.Item, Item.Handle, found.Name);
                EraseOwned(file, value.Item);
            }

            return value;
        }

        /// <summary>Takes out the entries of objects that were erased with the dictionary, for one brought back: AutoCAD 2021 gives it back empty.</summary>
        internal void DropErased()
        {
            List<Entry> entries = Indexed().Entries();

            if (entries.RemoveAll(e => Item.File.IsErasedObject(e.Handle)) > 0)
            {
                Write(entries);
            }
        }

        /// <summary>Takes out the entry that names an object, as AutoCAD's <c>Remove</c> of an id, and erases the object.</summary>
        /// <param name="value">The object.</param>
        /// <exception cref="ArgumentNullException">Thrown when the object is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when no entry names it.</exception>
        public void Remove(DxfDBObject value) => Remove(NameAt(value));

        /// <summary>
        /// Renames an entry, as AutoCAD's <c>SetName</c>; nothing where the name is the one it has. An anonymous group given a
        /// name that does not begin with <c>*</c> is anonymous no longer (group 70 of 0), as <see cref="DxfGroup.Name"/> makes it.
        /// </summary>
        /// <param name="oldName">The entry's name, letters of either case the same.</param>
        /// <param name="newName">Its new name.</param>
        /// <exception cref="ArgumentNullException">Thrown when a name is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the new name is empty or has a control character in it, or names
        /// another entry already.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the dictionary has no entry of the old name.</exception>
        public void SetName(string oldName, string newName)
        {
            CheckKey(newName, nameof(newName));
            string trimmed = newName.Trim();
            Node found = Find(oldName);

            if (found == null)
            {
                throw new KeyNotFoundException("The dictionary has no entry named " + oldName + ".");
            }

            if (string.Equals(found.Name, trimmed, StringComparison.Ordinal))
            {
                return;
            }

            Node other = Find(trimmed);

            if (other != null && other != found)
            {
                throw new ArgumentException(
                    "The dictionary has an entry named " + trimmed + " already, letters of either case the same.",
                    nameof(newName)
                );
            }

            Resident();
            Index index = Indexed();
            List<Entry> entries = index.Entries();
            int at = index.Nodes.IndexOf(found);
            entries[at] = new Entry(trimmed, entries[at].Handle, entries[at].Code);
            Write(entries);

            // An anonymous group given a name is anonymous no longer, as DxfGroup.Name makes it.
            if (!trimmed.StartsWith("*", StringComparison.Ordinal) && ObjectOf(entries[at].Handle) is DxfGroup group)
            {
                group.Named();
            }
        }

        /// <summary>
        /// Moves an entry to another place among the entries, its name and its object kept: the order the record lists them in,
        /// which the drawing's list of scales is shown in, as Move Up and Move Down of AutoCAD's Edit Drawing Scales change it.
        /// </summary>
        /// <param name="key">The entry's name, letters of either case the same.</param>
        /// <param name="index">Its new place, nought for the first; a place past the last puts it last.</param>
        /// <exception cref="KeyNotFoundException">Thrown when the dictionary has no entry of the name.</exception>
        internal void MoveEntry(string key, int index)
        {
            Node found = Find(key) ?? throw new KeyNotFoundException("The dictionary has no entry named " + key + ".");
            Resident();
            Index indexed = Indexed();
            List<Entry> entries = indexed.Entries();
            int at = indexed.Nodes.IndexOf(found);
            int to = Math.Max(0, Math.Min(index, entries.Count - 1));

            if (at == to)
            {
                return;
            }

            Entry moved = entries[at];
            entries.RemoveAt(at);
            entries.Insert(to, moved);
            Write(entries);
        }

        /// <summary>Gets an enumerator over the entries, in the order of the record.</summary>
        /// <returns>The enumerator.</returns>
        public IEnumerator<DxfDBDictionaryEntry> GetEnumerator()
        {
            foreach (Entry entry in Entries())
            {
                yield return new DxfDBDictionaryEntry(DxfReader.NameOf(entry.Key), ObjectOf(entry.Handle));
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Gives the dictionary as a line for debugging: its type, its handle and how many entries it has.</summary>
        /// <returns>The line, such as <c>DICTIONARY 2F, 3 entries</c>.</returns>
        public override string ToString() =>
            "DICTIONARY "
            + (Handle ?? string.Empty)
            + ", "
            + Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " entries";

        /// <summary>Returns <paramref name="baseName"/> if not in this dictionary, else <c>baseName_1</c>, <c>baseName_2</c> and on until free.</summary>
        internal string UniqueName(string baseName)
        {
            if (!Contains(baseName))
            {
                return baseName;
            }

            for (long n = 1; ; n++)
            {
                string next = baseName + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);

                if (!Contains(next))
                {
                    return next;
                }
            }
        }

        /// <summary>The entries of the record, each its name as written, the handle it names and the code it names it by, in their order.</summary>
        private List<Entry> Entries()
        {
            var entries = new List<Entry>();

            if (Item == null)
            {
                return entries;
            }

            string name = null;

            foreach (DxfTypedValue group in Item.File.ObjectGroupsOf(Item))
            {
                if (group.TypeCode == 3)
                {
                    name = group.Value;
                }
                else if ((group.TypeCode == 350 || group.TypeCode == 360) && name != null)
                {
                    entries.Add(new Entry(name, group.Value.Trim(), group.TypeCode));
                    name = null;
                }
            }

            return entries;
        }

        /// <summary>The first entry of a name, letters of either case the same; null where there is none.</summary>
        private Node Find(string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            return Item != null && Indexed().ByName.TryGetValue(key.Trim(), out List<Node> named) ? named[0] : null;
        }

        /// <summary>
        /// The entries of the record as it stands: those found before where it is the record they were found in, else read
        /// from it anew, as <see cref="Entries()"/> reads them.
        /// </summary>
        private Index Indexed()
        {
            DxfFile file = Item.File;
            DxfFile.Rec record = file.RecordAt(Item, 0);
            Index index = Volatile.Read(ref _index);

            if (index != null && Same(index.Record, record))
            {
                return index;
            }

            var places = new List<int>();
            IReadOnlyList<DxfTypedValue> groups = file.OwnGroupsOf(Item, 0, places);
            index = new Index(record);
            int name = -1;
            int start = -1;

            for (int i = 0; i < groups.Count; i++)
            {
                DxfTypedValue group = groups[i];
                index.Hard |= group.TypeCode == 280 && group.Value.Trim() == "1";

                if (group.TypeCode == 3)
                {
                    name = i;
                }
                else if ((group.TypeCode == 350 || group.TypeCode == 360) && name >= 0)
                {
                    start = start < 0 ? places[2 * name] : start;
                    index.Add(
                        groups[name].Value,
                        group.Value.Trim(),
                        group.TypeCode,
                        places[(2 * i) + 1] - places[2 * name]
                    );
                    name = -1;
                }
            }

            // The entries of a record this dictionary wrote stand one after the other from the first on.
            index.Start = Same(record, _written) ? start : -1;
            Volatile.Write(ref _index, index);
            return index;
        }

        /// <summary>Whether an entry can be written by splicing its own bytes: the record is the one the entries were found in, and as this dictionary wrote them.</summary>
        private bool Spliceable(Index index) => index.Start >= 0 && Same(index.Record, Item.File.RecordAt(Item, 0));

        /// <summary>
        /// Writes one entry in the place of the bytes of the record from <paramref name="from"/> to <paramref name="to"/>, or
        /// none where the name is null, as <see cref="Write"/> would write the entries; how many bytes it was written in.
        /// </summary>
        private int Splice(Index index, int from, int to, string key, int code, string handle)
        {
            KeyValuePair<int, string>[] groups =
                key == null
                    ? new KeyValuePair<int, string>[0]
                    : new[] { new KeyValuePair<int, string>(3, key), new KeyValuePair<int, string>(code, handle) };
            int written = Item.File.SpliceRecord(Item, 0, from, to, groups, false);
            _written = Item.File.RecordAt(Item, 0);
            index.Record = _written;
            return written;
        }

        /// <summary>Whether two records are the same bytes, which a record written anew is not.</summary>
        private static bool Same(DxfFile.Rec a, DxfFile.Rec b) =>
            a.Bytes != null && ReferenceEquals(a.Bytes, b.Bytes) && a.Start == b.Start && a.End == b.End;

        private static bool Ascii(string text)
        {
            foreach (char c in text)
            {
                if (c >= 0x80)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Writes the entries as the record's groups 3 and 350 or 360: each entry read by the code it was read with, a new one by
        /// 360 where the dictionary owns its entries hard (280 of 1), else 350.
        /// </summary>
        private void Write(List<Entry> entries)
        {
            DxfFile.Rec before = Item.File.RecordAt(Item, 0);
            bool hard = false;

            foreach (DxfTypedValue group in Item.File.ObjectGroupsOf(Item))
            {
                hard |= group.TypeCode == 280 && group.Value.Trim() == "1";
            }

            var groups = new List<KeyValuePair<int, string>>();

            foreach (Entry entry in entries)
            {
                groups.Add(new KeyValuePair<int, string>(3, entry.Key));
                groups.Add(
                    new KeyValuePair<int, string>(
                        entry.Code != 0 ? entry.Code
                            : hard ? 360
                            : 350,
                        entry.Handle
                    )
                );
            }

            Item.File.ReplaceOwn(Item, 0, EntryCodes, groups, Order, false);
            DxfFile.Rec after = Item.File.RecordAt(Item, 0);

            // Nothing is written where the groups are those the record has, which may be written otherwise.
            if (!Same(before, after))
            {
                _written = after;
            }
        }

        /// <summary>
        /// Erases an object and, where it is a dictionary, every entry it owns (its 330 the dictionary's handle), at any depth,
        /// from the deepest up: a dictionary taken out takes its sub-dictionaries and records with it at once.
        /// </summary>
        private static void EraseOwned(DxfFile file, DxfItem item) =>
            EraseOwned(file, item, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// <see cref="EraseOwned(DxfFile, DxfItem)"/> with the handles of the objects reached so far: each is taken once, so that
        /// a file whose owners run round in a ring, a dictionary owned by one of its own entries, ends rather than going round.
        /// </summary>
        private static void EraseOwned(DxfFile file, DxfItem item, HashSet<string> reached)
        {
            if (item.Handle != null && !reached.Add(DxfDatabase.HandleKey(item.Handle)))
            {
                return;
            }

            if (item.Type == "DICTIONARY" || item.Type == "ACDBDICTIONARYWDFLT")
            {
                string handle = item.Handle;
                string name = null;

                foreach (DxfTypedValue group in file.ObjectGroupsOf(item))
                {
                    if (group.TypeCode == 3)
                    {
                        name = group.Value;
                    }
                    else if ((group.TypeCode == 350 || group.TypeCode == 360) && name != null)
                    {
                        DxfItem child = file.ObjectItem(group.Value.Trim());

                        if (child != null && DxfDatabase.SameHandle(file.OwnerOf(child), handle))
                        {
                            EraseOwned(file, child, reached);
                        }

                        name = null;
                    }
                }
            }

            if (!item.IsRemoved)
            {
                file.RemoveRecord(item);
            }
        }

        /// <summary>An entry of the record: its name as written, the handle it names, and the code it names it by (350 or 360; nought for one new).</summary>
        private readonly struct Entry
        {
            internal Entry(string key, string handle, int code)
            {
                Key = key;
                Handle = handle;
                Code = code;
            }

            internal string Key { get; }

            internal string Handle { get; }

            internal int Code { get; }
        }

        /// <summary>
        /// The entries of the record in their order, found by name and by handle, letters of either case the same, the first in
        /// the order where two have one; where the record is as the dictionary wrote it, where the first begins.
        /// </summary>
        private sealed class Index
        {
            private int _order;

            internal Index(DxfFile.Rec record)
            {
                Record = record;
            }

            /// <summary>The record the entries are those of.</summary>
            internal DxfFile.Rec Record { get; set; }

            internal List<Node> Nodes { get; } = new List<Node>();

            internal Dictionary<string, List<Node>> ByName { get; } =
                new Dictionary<string, List<Node>>(StringComparer.OrdinalIgnoreCase);

            internal Dictionary<string, List<Node>> ByHandle { get; } =
                new Dictionary<string, List<Node>>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Whether the record has a group 280 of 1, by which a new entry is named by a 360.</summary>
            internal bool Hard { get; set; }

            /// <summary>Where the first entry begins, counted in bytes from the record's start; -1 where the entries are not known to stand together as written.</summary>
            internal int Start { get; set; } = -1;

            /// <summary>How many bytes the entries take, where they stand together.</summary>
            internal int Length { get; private set; }

            /// <summary>The handle of the dictionary, once read, which the objects it owns name as their owner.</summary>
            internal string Owner { get; set; }

            /// <summary>A number <c>n</c> such that every name <c>*A1</c> to <c>*A(n-1)</c> has an entry.</summary>
            internal int Anonymous { get; set; } = 1;

            /// <summary>Puts an entry last.</summary>
            internal void Add(string key, string handle, int code, int length)
            {
                var node = new Node(key, handle, code, length, _order++);
                Nodes.Add(node);
                Link(ByName, node.Name, node);
                Link(ByHandle, node.Handle, node);
                Length += length;
            }

            /// <summary>Names another handle by the entry at a place, its name and code kept, written in a number of bytes.</summary>
            internal void Put(int at, string handle, int length)
            {
                Node old = Nodes[at];
                var node = new Node(old.Key, handle, old.Code, length, old.Order);
                Nodes[at] = node;
                List<Node> named = ByName[old.Name];
                named[named.IndexOf(old)] = node;
                Unlink(ByHandle, old.Handle, old);
                Link(ByHandle, handle, node);
                Length += length - old.Length;
            }

            /// <summary>Takes out the entry at a place.</summary>
            internal void RemoveAt(int at)
            {
                Node old = Nodes[at];
                Nodes.RemoveAt(at);
                Unlink(ByName, old.Name, old);
                Unlink(ByHandle, old.Handle, old);
                Length -= old.Length;
                Anonymous = 1;
                Start = Nodes.Count == 0 ? -1 : Start;
            }

            /// <summary>Where an entry begins, counted in bytes from the record's start, and its place among the entries.</summary>
            internal int Offset(Node node, out int at)
            {
                int offset = Start;

                for (at = 0; Nodes[at] != node; at++)
                {
                    offset += Nodes[at].Length;
                }

                return offset;
            }

            /// <summary>The entries as <see cref="DxfDBDictionary.Entries()"/> reads them, to be written whole.</summary>
            internal List<Entry> Entries() => Nodes.ConvertAll(n => new Entry(n.Key, n.Handle, n.Code));

            /// <summary>Puts an entry among those of a name or handle, in the order of the record.</summary>
            private static void Link(Dictionary<string, List<Node>> map, string key, Node node)
            {
                if (!map.TryGetValue(key, out List<Node> nodes))
                {
                    map.Add(key, new List<Node> { node });
                    return;
                }

                int at = nodes.Count;

                while (at > 0 && nodes[at - 1].Order > node.Order)
                {
                    at--;
                }

                nodes.Insert(at, node);
            }

            private static void Unlink(Dictionary<string, List<Node>> map, string key, Node node)
            {
                List<Node> nodes = map[key];
                nodes.Remove(node);

                if (nodes.Count == 0)
                {
                    map.Remove(key);
                }
            }
        }

        /// <summary>An entry of the record as <see cref="Index"/> keeps it: an <see cref="Entry"/>, its name read and the bytes it takes.</summary>
        private sealed class Node
        {
            internal Node(string key, string handle, int code, int length, int order)
            {
                Key = key;
                Name = DxfReader.NameOf(key);
                Handle = handle;
                Code = code;
                Length = length;
                Order = order;
            }

            /// <summary>The name as written.</summary>
            internal string Key { get; }

            /// <summary>The name as read, its escapes and the spaces around it taken off, as entries are found by.</summary>
            internal string Name { get; }

            internal string Handle { get; }

            internal int Code { get; }

            /// <summary>How many bytes its two groups take, where the record is as the dictionary wrote it.</summary>
            internal int Length { get; }

            /// <summary>Its place in the order of the record, which it keeps while entries before it are taken out.</summary>
            internal int Order { get; }
        }

        /// <summary>The file of the dictionary, which it is in and not erased from.</summary>
        private DxfFile Resident()
        {
            if (Item == null)
            {
                throw new InvalidOperationException("The dictionary is in no file: add it to one first.");
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The dictionary " + Handle + " is erased, and is not changed.");
            }

            return Item.File;
        }

        /// <summary>The object of a handle of the file: a dictionary, or one of no class of its own; null where there is none.</summary>
        private DxfDBObject ObjectOf(string handle)
        {
            DxfItem item = Item?.File.ObjectItem(handle);
            return item == null ? null : OfObject(item);
        }

        internal static void CheckKey(string key, string parameter)
        {
            if (key == null)
            {
                throw new ArgumentNullException(parameter);
            }

            if (key.Trim().Length == 0)
            {
                throw new ArgumentException("The name of an entry has to be given.", parameter);
            }

            foreach (char c in key)
            {
                if (c < ' ')
                {
                    throw new ArgumentException(
                        "The name of an entry has no control character in it: '" + key + "' has one.",
                        parameter
                    );
                }
            }
        }
    }
}
