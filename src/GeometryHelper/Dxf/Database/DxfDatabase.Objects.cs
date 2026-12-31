using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    // The objects of the OBJECTS section AutoCAD's Database reaches by their ids: the named object dictionary and the
    // dictionaries named in it, the layouts, and the properties of the drawing (DWGPROPS).
    public sealed partial class DxfDatabase
    {
        private Dictionary<string, DxfItem> _entities;
        private int _entitiesAt = -1;

        // The handles found on two entities, the only ones a handle found erased is walked for.
        private HashSet<string> _twice;
        private readonly object _entitiesMade = new object();

        // The records of the tables and the tables (their objects), and the records that follow an entity (their records), by
        // handle, as at an edit count; made under the lock the entities by handle are made under.
        private Dictionary<string, object> _others;
        private int _othersAt = -1;
        private int _othersBut = -1;

        /// <summary>
        /// Gets the named object dictionary, as AutoCAD's <c>NamedObjectsDictionaryId</c> names it: the first DICTIONARY of the
        /// OBJECTS section, which names every other dictionary of the drawing (ACAD_GROUP, ACAD_LAYOUT and on); null in a file
        /// of R12, or one with no OBJECTS section.
        /// </summary>
        public DxfDBDictionary NamedObjectsDictionary
        {
            get
            {
                DxfItem root = File.HoldsObjects ? File.ObjectItem(File.RootDictionaryHandle()) : null;
                return root == null ? null : DxfDBObject.OfObject(root) as DxfDBDictionary;
            }
        }

        /// <summary>Gets the dictionary of groups (ACAD_GROUP), as AutoCAD's <c>GroupDictionaryId</c> names it, each a <see cref="DxfGroup"/> under its name; null where the drawing has none.</summary>
        public DxfDBDictionary GroupDictionary => Named("ACAD_GROUP");

        /// <summary>Gets the dictionary of layouts (ACAD_LAYOUT), as AutoCAD's <c>LayoutDictionaryId</c> names it, each a <see cref="DxfLayout"/> under its name; null where the drawing has none.</summary>
        public DxfDBDictionary LayoutDictionary => Named("ACAD_LAYOUT");

        /// <summary>Gets the dictionary of multileader styles (ACAD_MLEADERSTYLE), as AutoCAD's <c>MLeaderStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary MLeaderStyleDictionary => Named("ACAD_MLEADERSTYLE");

        /// <summary>Gets the dictionary of table styles (ACAD_TABLESTYLE), as AutoCAD's <c>TableStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary TableStyleDictionary => Named("ACAD_TABLESTYLE");

        /// <summary>
        /// A copy of <paramref name="file"/>, this drawing's file as it is to be saved, in which the cells of a table hold the
        /// table's own lines of their rows (<see cref="DxfTable.CarryKindLines"/>); null where no table of this drawing lacks
        /// one. Asked of this drawing, so that a save with none reads no drawing made to be saved.
        /// </summary>
        internal DxfFile WithTableLines(DxfFile file)
        {
            IEnumerable<DxfTable> Lined(DxfDatabase of) =>
                of
                    ._blockTable.SelectMany(b => b.AllItems())
                    .Where(item => item.Type == "ACAD_TABLE" && item.File.FlagsKindLines(item))
                    .Select(item => (DxfTable)DxfEntity.Of(item));

            if (!file.Supports(1012) || !File.HasKindLines() || !Lined(this).Any(table => table.CarryKindLines(false)))
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);

            foreach (DxfTable table in Lined(copy).ToList())
            {
                table.CarryKindLines(true);
            }

            return copy.File;
        }

        /// <summary>
        /// A copy of the drawing's file, to be converted to a version before R2007, in which every cell of a table that shows
        /// a line without a lineweight gives it one (<see cref="DxfTable.CarryShownWeights"/>); null where none lacks one.
        /// </summary>
        internal DxfFile WithShownWeights(DxfFile file)
        {
            IEnumerable<DxfTable> Lacking(DxfDatabase of) =>
                of
                    ._blockTable.SelectMany(b => b.AllItems())
                    .Where(item => item.Type == "ACAD_TABLE")
                    .Select(item => (DxfTable)DxfEntity.Of(item))
                    .Where(table => table.CarryShownWeights(false));

            if (!file.Supports(1021) || !Lacking(this).Any())
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);

            foreach (DxfTable table in Lacking(copy).ToList())
            {
                table.CarryShownWeights(true);
            }

            return copy.File;
        }

        /// <summary>
        /// A copy of the drawing's file, for a DWG, in which every table that names no table style of the drawing (342) names
        /// one: a DXF may hold such a table, which AutoCAD 2021 gives Standard as it reads it, but whose DWG crashed it. Null
        /// where every table names one, as in every drawing AutoCAD saved.
        /// </summary>
        internal DxfFile WithTableStyles(DxfFile file)
        {
            IEnumerable<DxfTable> Unstyled(DxfDatabase of) =>
                of
                    ._blockTable.SelectMany(b => b.AllItems())
                    .Where(item => item.Type == "ACAD_TABLE")
                    .Select(item => (DxfTable)DxfEntity.Of(item))
                    .Where(table => table.TableStyleName == null);

            if (!file.HasMarkers || !Unstyled(this).Any())
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);

            foreach (DxfTable table in Unstyled(copy).ToList())
            {
                table.NameAStyle(copy);
            }

            return copy.File;
        }

        /// <summary>Gets the dictionary of multiline styles (ACAD_MLINESTYLE), as AutoCAD's <c>MLStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary MLStyleDictionary => Named("ACAD_MLINESTYLE");

        /// <summary>Gets the dictionary of materials (ACAD_MATERIAL), as AutoCAD's <c>MaterialDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary MaterialDictionary => Named("ACAD_MATERIAL");

        /// <summary>Gets the dictionary of page setups (ACAD_PLOTSETTINGS), as AutoCAD's <c>PlotSettingsDictionaryId</c> names it, each a <see cref="DxfPlotSettings"/>; null where the drawing has none.</summary>
        public DxfDBDictionary PlotSettingsDictionary => Named("ACAD_PLOTSETTINGS");

        /// <summary>Gets the dictionary of plot style names (ACAD_PLOTSTYLENAME), as AutoCAD's <c>PlotStyleNameDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary PlotStyleNameDictionary => Named("ACAD_PLOTSTYLENAME");

        /// <summary>Gets the dictionary of colours of colour books (ACAD_COLOR), as AutoCAD's <c>ColorDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary ColorDictionary => Named("ACAD_COLOR");

        /// <summary>Gets the dictionary of visual styles (ACAD_VISUALSTYLE), as AutoCAD's <c>VisualStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary VisualStyleDictionary => Named("ACAD_VISUALSTYLE");

        /// <summary>Gets the dictionary of detail view styles (ACAD_DETAILVIEWSTYLE), as AutoCAD's <c>DetailViewStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary DetailViewStyleDictionary => Named("ACAD_DETAILVIEWSTYLE");

        /// <summary>Gets the dictionary of section view styles (ACAD_SECTIONVIEWSTYLE), as AutoCAD's <c>SectionViewStyleDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary SectionViewStyleDictionary => Named("ACAD_SECTIONVIEWSTYLE");

        /// <summary>Gets the dictionary of data links (ACAD_DATALINK), as AutoCAD's <c>DataLinkDictionaryId</c> names it; null where the drawing has none.</summary>
        public DxfDBDictionary DataLinkDictionary => Named("ACAD_DATALINK");

        /// <summary>
        /// Gets the layouts of the drawing, the LAYOUTs of its layout dictionary in the order of their tabs (group 71), Model
        /// first, as AutoCAD's layout tabs stand; those of one tab number by name, then by handle. Empty for a file of R12, which
        /// has none.
        /// </summary>
        /// <remarks>AutoCAD reaches them through its <c>LayoutManager</c> and <c>LayoutDictionaryId</c>; here they are a list.</remarks>
        public IReadOnlyList<DxfLayout> Layouts
        {
            get
            {
                var layouts = new List<DxfLayout>();
                DxfDBDictionary dictionary = LayoutDictionary;

                if (dictionary != null)
                {
                    foreach (DxfDBDictionaryEntry entry in dictionary)
                    {
                        if (entry.Value is DxfLayout layout)
                        {
                            layouts.Add(layout);
                        }
                    }
                }

                layouts.Sort(
                    (a, b) =>
                    {
                        int order = a.TabOrder.CompareTo(b.TabOrder);
                        order = order != 0 ? order : string.CompareOrdinal(a.LayoutName, b.LayoutName);
                        return order != 0 ? order : CompareHandles(a.Handle, b.Handle);
                    }
                );

                return layouts.AsReadOnly();
            }
        }

        /// <summary>
        /// Gets the viewports of the layout the drawing shows, as AutoCAD's <c>GetViewports</c> gives their ids: where it shows
        /// paper space (<see cref="TileMode"/> false), the VIEWPORTs of <see cref="PaperSpace"/> in the order of the file, the one
        /// of <see cref="DxfViewport.Number"/> 1 that shows the sheet itself among them, as its layout's
        /// <see cref="DxfLayout.GetViewports"/> gives them. A drawing ezdxf made, shown in paper space with a viewport 1 and one
        /// 200 by 150 on its sheet, gives the two.
        /// </summary>
        /// <remarks>
        /// Where the drawing shows model space, or the viewports of paper space are not asked for, none: the viewports AutoCAD gives
        /// then are the records of the VPORT table that tile model space, which <see cref="ViewportTable"/> gives.
        /// </remarks>
        /// <param name="getPaperspaceVports">Whether the viewports of paper space are asked for, as AutoCAD's
        /// <c>bGetPaperspaceVports</c>.</param>
        /// <returns>The viewports, a new list.</returns>
        public IReadOnlyList<DxfViewport> GetViewports(bool getPaperspaceVports)
        {
            var viewports = new List<DxfViewport>();

            if (getPaperspaceVports && !TileMode)
            {
                foreach (DxfEntity entity in PaperSpace)
                {
                    if (entity is DxfViewport viewport)
                    {
                        viewports.Add(viewport);
                    }
                }
            }

            return viewports.AsReadOnly();
        }

        /// <summary>
        /// Gets or sets the properties of the drawing, as AutoCAD's <c>SummaryInfo</c>: those of its DWGPROPS, the XRECORD of
        /// the named object dictionary AutoCAD keeps them in, its title (group 2), subject (3), author (4), comments (6),
        /// keywords (7), who saved it last (8), its revision (9), the base of its hyperlinks (the group 1 after its dates) and its
        /// custom properties: each <c>name=value</c> in a group 300 to 309, then those of a list after the group 90 that follows
        /// the base of the hyperlinks, where one follows it, each a name and a value in two groups 1, then each <c>name=value</c>
        /// in a group 300 after those, as AutoCAD 2021 saved the eleventh and twelfth of twelve. The base of the hyperlinks
        /// is the header's <c>$HYPERLINKBASE</c> where that is not empty, as AutoCAD 2021 reads it there. A drawing with no
        /// DWGPROPS, as AutoCAD saves one of R2004 or later, gives the texts of its header, <c>$TITLE</c>, <c>$SUBJECT</c>,
        /// <c>$AUTHOR</c>, <c>$COMMENTS</c>, <c>$KEYWORDS</c>, <c>$LASTSAVEDBY</c> and <c>$REVISIONNUMBER</c>, and its custom properties, each the
        /// value of a <c>$CUSTOMPROPERTYTAG</c> and of the <c>$CUSTOMPROPERTY</c> after it, in their order: AutoCAD 2021 saved a
        /// drawing of R2018 titled Plate B-12, of the custom properties Project and Checked by, with <c>$TITLE</c>,
        /// <c>$AUTHOR</c> and two such pairs after <c>$DWGCODEPAGE</c>, and no DWGPROPS. Empty where the drawing has none.
        /// </summary>
        /// <value>
        /// <para>
        /// Set in a drawing of R2004 (AC1018) or later, written in its header as AutoCAD 2021 writes a drawing of R2018: each
        /// text not empty in its variable, <c>$TITLE</c>, <c>$SUBJECT</c>, <c>$AUTHOR</c>, <c>$KEYWORDS</c>, <c>$COMMENTS</c>,
        /// <c>$LASTSAVEDBY</c> and <c>$REVISIONNUMBER</c>, then a <c>$CUSTOMPROPERTYTAG</c> and a <c>$CUSTOMPROPERTY</c> for each custom property, as
        /// many as there are, after <c>$DWGCODEPAGE</c>, as AutoCAD 2021 wrote the header of R2004, R2010 and R2018; an empty text has
        /// no variable (except an empty <see cref="DxfDatabaseSummaryInfo.LastSavedBy"/>, which keeps any existing <c>$LASTSAVEDBY</c> in place),
        /// and the base of the hyperlinks goes to <c>$HYPERLINKBASE</c>. A DWGPROPS the drawing has is taken out,
        /// as AutoCAD 2021 saved one of R2018 read with a DWGPROPS without it.
        /// </para>
        /// <para>
        /// Set in a drawing of R13 to R2000, the DWGPROPS written anew, as AutoCAD 2021 writes one of R2000 and reads it back:
        /// its marker <c>DWGPROPS COOKIE</c> (1), the texts, the custom properties in the ten groups 300 to 309 (<c>=</c> where
        /// there is none), the time spent on it and the dates it was made and saved (40, 41, 42, those of a DWGPROPS kept, else
        /// the header's <c>$TDINDWG</c>, <c>$TDCREATE</c> and <c>$TDUPDATE</c>), the base of its hyperlinks and the count of the
        /// custom properties (90), and each after the tenth in a group 300 after the count, as AutoCAD 2021 saved twelve as
        /// R2000 and read them back; the groups after those kept as they were. A list of them after the group 90 of two groups
        /// 1 each, which AutoCAD 2021 does not read, is written no more. The base of the hyperlinks is written to the header's
        /// <c>$HYPERLINKBASE</c> too, in a drawing of R2000, and each text the header holds already is set there as well, so
        /// that the two agree. A drawing with none is given one, owned by the named object dictionary. Properties the same as
        /// the drawing has change nothing, in a drawing of any version.
        /// </para>
        /// <para>
        /// <c>db.SummaryInfo = new DxfDatabaseSummaryInfoBuilder(db.SummaryInfo) { Title = "Plate B-12" }.ToDatabaseSummaryInfo()</c>
        /// gives the drawing its title, its other properties kept.
        /// </para>
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the properties set are null.</exception>
        /// <exception cref="ArgumentException">Thrown when set in a drawing older than R2004 with a custom property whose name
        /// has an equals sign in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file of R12, or one older than R2004 with no named
        /// object dictionary.</exception>
        public DxfDatabaseSummaryInfo SummaryInfo
        {
            get
            {
                DxfXrecord properties = DwgProps();
                string hyperlinkBase = HyperlinkBase;

                if (properties == null)
                {
                    string[] texts = DxfDatabaseSummaryInfo
                        .HeaderTexts.Select(name => File.HeaderOf(name) == null ? null : TextOf(name, 1, string.Empty))
                        .ToArray();
                    List<KeyValuePair<string, string>> custom = HeaderCustomProperties();
                    return texts.All(t => t == null) && hyperlinkBase.Length == 0 && custom.Count == 0
                        ? DxfDatabaseSummaryInfo.Empty
                        : new DxfDatabaseSummaryInfo(texts, hyperlinkBase, custom);
                }

                DxfDatabaseSummaryInfo read = DxfDatabaseSummaryInfo.Read(properties.Data);
                return hyperlinkBase.Length == 0 ? read : read.WithHyperlinkBase(hyperlinkBase);
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (value.Equals(SummaryInfo))
                {
                    return;
                }

                if (File.Supports(1018))
                {
                    WriteSummaryToHeader(value);
                    return;
                }

                DxfDBDictionary root = NamedObjectsDictionary
                    ?? throw new InvalidOperationException(
                        "A DXF "
                            + (Version ?? "with no version")
                            + " has no named object dictionary to hold DWGPROPS: R13 (AC1012) brought it."
                    );
                DxfXrecord properties = DwgProps();

                foreach (KeyValuePair<string, string> property in value.CustomProperties)
                {
                    if (property.Key.IndexOf('=') >= 0)
                    {
                        throw new ArgumentException(
                            "The name of a custom property has no equals sign in it, which ends it in DWGPROPS: '"
                                + property.Key
                                + "' has one.",
                            nameof(value)
                        );
                    }
                }

                List<DxfTypedValue> data = value.Written(
                    properties?.Data,
                    Header("$TDINDWG"),
                    Header("$TDCREATE"),
                    Header("$TDUPDATE")
                );

                if (properties != null)
                {
                    properties.Data = data;
                }
                else
                {
                    root.SetAt("DWGPROPS", new DxfXrecord { Data = data });
                }

                // The header's base of the hyperlinks, which AutoCAD reads, and each text a drawing AutoCAD saved holds there.
                if (File.Supports(1015))
                {
                    HyperlinkBase = value.HyperlinkBase;
                }

                string[] now = value.Texts;

                for (int i = 0; i < DxfDatabaseSummaryInfo.HeaderTexts.Length; i++)
                {
                    string headerName = DxfDatabaseSummaryInfo.HeaderTexts[i];

                    if (
                        File.HeaderOf(headerName) != null
                        && !string.Equals(now[i], TextOf(headerName, 1, string.Empty), StringComparison.Ordinal)
                    )
                    {
                        Set(headerName, 1, DxfReader.InCaretForm(now[i]));
                    }
                }
            }
        }

        /// <summary>
        /// Gets the object of a handle, as AutoCAD's <c>GetObjectId(false, handle, 0)</c> gives its id: an entity of model space,
        /// paper space or a block (a VERTEX of a POLYLINE and an ATTRIB of an INSERT among them), an object of the OBJECTS section,
        /// a record of the layer, linetype, text style, dimension style, block, UCS, view or viewport table, or one of those
        /// eight tables; letters of either case the same. <c>db.GetObject("2F")</c> of a drawing whose layer steel has the handle
        /// 2F gives that <see cref="DxfLayerTableRecord"/>.
        /// </summary>
        /// <remarks>
        /// The library has no class for the other records that carry a handle, and finds none of them: the table of
        /// applications (APPID) and its records, and the BLOCK and ENDBLK that open and close a block. The objects are found by
        /// handle in one walk of the drawing, kept until the drawing next changes, so that many questions between two changes
        /// cost one walk.
        /// </remarks>
        /// <param name="handle">The handle, as the file writes it, hexadecimal.</param>
        /// <returns>The object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the handle is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the drawing has no object of the handle, or it is erased, as AutoCAD
        /// answers eUnknownHandle.</exception>
        public DxfDBObject GetObject(string handle)
        {
            if (!TryGetObject(handle, out DxfDBObject found))
            {
                throw new KeyNotFoundException("The drawing has no object of the handle " + handle + ".");
            }

            return found;
        }

        /// <summary>
        /// Gets the object of a handle, as <see cref="GetObject"/> finds it; false, with null, where the drawing has none of the
        /// handle, the handle is not hexadecimal, or the object is erased.
        /// </summary>
        /// <param name="handle">The handle, hexadecimal.</param>
        /// <param name="value">The object; null where there is none.</param>
        /// <returns>Whether there is one.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the handle is null.</exception>
        public bool TryGetObject(string handle, out DxfDBObject value)
        {
            if (handle == null)
            {
                throw new ArgumentNullException(nameof(handle));
            }

            value = null;
            string key = handle.Trim();

            if (
                !ulong.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong number)
                || number == 0
            )
            {
                return false;
            }

            // Where no two records of the file have one handle, what has this one is one thing only, and an object or a table's
            // record is found with no walk of the entities: of a drawing of 6 400 blocks, 450 ms at the first look for a layer
            // after every undo.
            value = (File.HandlesOnce && !EntitiesIndexed ? ObjectOrRecord(key) : null)
                ?? (DxfDBObject)EntityByHandle(key)
                ?? (File.HoldsObjects && File.ObjectItem(key) is DxfItem item ? DxfDBObject.OfObject(item) : null)
                ?? OtherByHandle(key);

            if (value != null && value.IsErased)
            {
                value = null;
            }

            return value != null;
        }

        /// <summary>Whether the entities have been indexed by handle, as the first look for one indexes them.</summary>
        internal bool EntitiesIndexed => Volatile.Read(ref _entities) != null;

        // The tables and their records by handle, without the entities and what follows them, kept until the records change
        // otherwise than by an entity erased, as those of OtherByHandle are.
        private Dictionary<string, DxfDBObject> _tabled;
        private long _tabledAt;

        private DxfDBObject ObjectOrRecord(string key)
        {
            if (File.HoldsObjects && File.ObjectItem(key) is DxfItem item)
            {
                return DxfDBObject.OfObject(item);
            }

            lock (_entitiesMade)
            {
                if (_tabled == null || _tabledAt != File.EditCountButErasures)
                {
                    var tabled = new Dictionary<string, DxfDBObject>(StringComparer.OrdinalIgnoreCase);

                    void Keep(DxfDBObject found)
                    {
                        string own = found.Handle;

                        if (own != null && !tabled.ContainsKey(HandleKey(own)))
                        {
                            tabled.Add(HandleKey(own), found);
                        }
                    }

                    foreach (DxfSymbolTable table in Tables())
                    {
                        Keep(table);

                        foreach (object record in table)
                        {
                            if (record is DxfDBObject found)
                            {
                                Keep(found);
                            }
                        }
                    }

                    _tabled = tabled;
                    _tabledAt = File.EditCountButErasures;
                }

                return _tabled.TryGetValue(HandleKey(key), out DxfDBObject held) ? held : null;
            }
        }

        private DxfSymbolTable[] Tables() =>
            new DxfSymbolTable[]
            {
                LayerTable,
                LinetypeTable,
                TextStyleTable,
                DimStyleTable,
                BlockTable,
                UcsTable,
                ViewTable,
                ViewportTable,
            };

        /// <summary>
        /// The object of the OBJECTS section of a handle, as <see cref="TryGetObject"/> finds it, without the walk of every
        /// entity that looks for an entity first: for a handle known to be an object's, such as a table style's. Null where
        /// there is none, the handle is not hexadecimal, or the object is erased.
        /// </summary>
        internal DxfDBObject ObjectByHandle(string handle)
        {
            if (
                handle == null
                || !ulong.TryParse(
                    handle.Trim(),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out ulong number
                )
                || number == 0
                || !File.HoldsObjects
                || !(File.ObjectItem(handle.Trim()) is DxfItem item)
            )
            {
                return null;
            }

            DxfDBObject found = DxfDBObject.OfObject(item);
            return found != null && found.IsErased ? null : found;
        }

        /// <summary>
        /// Gets how many objects the drawing holds, as AutoCAD's <c>ApproxNumObjects</c>: those <see cref="GetObject"/> finds by
        /// handle, the entities of every space and block with their vertices and attributes, the objects of the OBJECTS section,
        /// and the eight tables it reads with their records; those erased left out. AutoCAD counts the records of the table the
        /// library has no class for as well (APPID) and the BLOCK and ENDBLK of each block, so its number is somewhat higher.
        /// A drawing of R12 that writes no handles counts none. The drawing is walked once for each question, its
        /// entities and its records under the lock <see cref="ItemByHandle"/> takes, so that it may be asked while other threads
        /// copy from it or look objects up by handle.
        /// </summary>
        public int ApproxNumObjects
        {
            get
            {
                int count = 0;

                lock (_entitiesMade)
                {
                    IndexEntities();

                    foreach (DxfItem entity in _entities.Values)
                    {
                        if (!entity.IsRemoved)
                        {
                            count++;
                        }
                    }

                    if (_others == null || _othersAt != File.EditCount)
                    {
                        IndexOthers();
                    }

                    count += _others.Count;
                }

                return count + (File.HoldsObjects ? File.ObjectCount() : 0);
            }
        }

        /// <summary>
        /// A record of a table of the drawing, or the table, or a record that follows an entity (a VERTEX or an ATTRIB), of a
        /// handle; null where there is none. They are found by handle in one walk, made again once the records change otherwise
        /// than by an entity erased, under the lock <see cref="ItemByHandle"/> takes, as several threads may look them up at
        /// once.
        /// </summary>
        private DxfDBObject OtherByHandle(string handle)
        {
            object found;

            lock (_entitiesMade)
            {
                // An entity erased leaves the index good: what followed it is found erased, as where it is not found.
                if (_others == null || _othersBut != File.EditCountButErasures)
                {
                    IndexOthers();
                }

                string key = HandleKey(handle);

                if (!_others.TryGetValue(key, out found))
                {
                    return null;
                }

                // One erased since may have another of its handle behind it, in a file that gives a handle twice.
                if (found is DxfItem erased && erased.IsRemoved && _othersAt != File.EditCount)
                {
                    IndexOthers();

                    if (!_others.TryGetValue(key, out found))
                    {
                        return null;
                    }
                }
            }

            return found as DxfDBObject ?? DxfEntity.Of((DxfItem)found);
        }

        /// <summary>
        /// Finds the records of the tables, the tables and the records that follow an entity by their handles, in one walk: the
        /// tables in the order layer, linetype, text style, dimension style and block, each before its records, then the
        /// followers; the first of a handle kept.
        /// </summary>
        private void IndexOthers()
        {
            var others = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            void Keep(string own, object found)
            {
                if (own != null)
                {
                    string key = HandleKey(own);

                    if (!others.ContainsKey(key))
                    {
                        others.Add(key, found);
                    }
                }
            }

            foreach (DxfSymbolTable table in Tables())
            {
                Keep(table.Handle, table);

                foreach (object record in table)
                {
                    if (record is DxfDBObject found)
                    {
                        Keep(found.Handle, found);
                    }
                }
            }

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                foreach (DxfItem entityItem in block.AllItems())
                {
                    int count = File.RecordCount(entityItem);

                    for (int r = 1; r < count; r++)
                    {
                        DxfItem follower = File.FollowerOf(entityItem, r);
                        Keep(follower.Handle, follower);
                    }
                }
            }

            _others = others;
            _othersAt = File.EditCount;
            _othersBut = File.EditCountButErasures;
        }

        /// <summary>
        /// A handle as it is found by: trimmed and with its leading zeros left off, as a handle is a hexadecimal number and
        /// <c>001F</c> is <c>1F</c>; letters of either case are the same where it is compared as OrdinalIgnoreCase.
        /// </summary>
        internal static string HandleKey(string handle)
        {
            string text = handle.Trim();

            if (text.Length < 2 || text[0] != '0')
            {
                return text;
            }

            text = text.TrimStart('0');
            return text.Length == 0 ? "0" : text;
        }

        /// <summary>
        /// Whether two handles are the same handle as <see cref="HandleKey"/> reads them: <c>001F</c> and <c>1f</c> are the
        /// same; a null is the same only as a null, as <c>string.Equals</c> has it.
        /// </summary>
        internal static bool SameHandle(string a, string b) =>
            a == null || b == null
                ? a == b
                : string.Equals(HandleKey(a), HandleKey(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The entity of a handle among those of model space, paper space and every block, letters of either case the same; null
        /// where the drawing has none of that handle, or it is erased. The entities are found by handle in one walk of the
        /// drawing, and those appended since are taken in as they are asked for: an entity appended between two questions costs
        /// no walk, so that a loop that appends to a drawing and to a group stays linear. An entity converted keeps its handle
        /// in a record of its own, which is taken in the same way, so that a handle found erased costs no walk either: only one
        /// the drawing gave to two entities is looked for again, once for each change of the records.
        /// </summary>
        internal DxfEntity EntityByHandle(string handle)
        {
            DxfItem item = ItemByHandle(handle);
            return item == null ? null : DxfEntity.Of(item);
        }

        /// <summary>
        /// The record of the entity of a handle, as <see cref="EntityByHandle"/> finds it; null where there is none. Looked up
        /// under a lock, as the entities by handle are made and taken in as they are asked for, and several threads copying from
        /// the drawing at once look up the entities a copy names.
        /// </summary>
        internal DxfItem ItemByHandle(string handle)
        {
            if (handle == null)
            {
                return null;
            }

            string key = HandleKey(handle);

            lock (_entitiesMade)
            {
                if (_entities == null)
                {
                    IndexEntities();
                }
                else
                {
                    foreach (DxfItem joined in File.TakeJoined())
                    {
                        string own = joined.Handle;

                        if (own == null || joined.IsRemoved)
                        {
                            continue;
                        }

                        string taken = HandleKey(own);

                        if (_entities.TryGetValue(taken, out DxfItem held) && held != joined && !held.IsRemoved)
                        {
                            _twice.Add(taken);
                        }

                        _entities[taken] = joined;
                    }
                }

                if (!_entities.TryGetValue(key, out DxfItem found))
                {
                    return null;
                }

                if (!found.IsRemoved)
                {
                    return found;
                }

                if (_entitiesAt == File.EditCount || !_twice.Contains(key))
                {
                    return null;
                }

                IndexEntities();
                return _entities.TryGetValue(key, out found) && !found.IsRemoved ? found : null;
            }
        }

        /// <summary>Finds every entity of the drawing by its handle, in one walk; the first of a handle kept.</summary>
        private void IndexEntities()
        {
            File.TakeJoined();
            var entities = new Dictionary<string, DxfItem>(StringComparer.OrdinalIgnoreCase);
            var twice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                foreach (DxfItem entity in block.AllItems())
                {
                    // The handle alone: reading the look of each with it was 63 % of this walk.
                    string own = entity.HandleAlone;

                    if (own != null)
                    {
                        string key = HandleKey(own);

                        if (!entities.ContainsKey(key))
                        {
                            entities.Add(key, entity);
                        }
                        else
                        {
                            twice.Add(key);
                        }
                    }
                }
            }

            _entities = entities;
            _twice = twice;
            _entitiesAt = File.EditCount;
        }

        /// <summary>The dictionary of a name in the named object dictionary; null where there is none.</summary>
        private DxfDBDictionary Named(string name)
        {
            DxfDBDictionary root = NamedObjectsDictionary;
            return root != null && root.Contains(name) ? root.GetAt(name) as DxfDBDictionary : null;
        }

        /// <summary>
        /// The custom properties of the header, each the value of a <c>$CUSTOMPROPERTYTAG</c> and of the
        /// <c>$CUSTOMPROPERTY</c> after it, in the order of the file; a tag with no value after it has an empty one.
        /// </summary>
        private List<KeyValuePair<string, string>> HeaderCustomProperties() =>
            DxfDatabaseSummaryInfo.PairCustomProperties(
                File.HeaderInOrder()
                    .Where(v => v.Key == "$CUSTOMPROPERTYTAG" || v.Key == "$CUSTOMPROPERTY")
                    .Select(v => new KeyValuePair<string, string>(
                        v.Key,
                        v.Value.Count > 0
                            ? DxfReader.Decode(DxfReader.Carets(v.Value[0].Value ?? string.Empty))
                            : string.Empty
                    ))
            );

        /// <summary>
        /// Writes the properties of a drawing of R2004 or later in its header, as <see cref="SummaryInfo"/> says, and takes out
        /// the DWGPROPS it has.
        /// </summary>
        private void WriteSummaryToHeader(DxfDatabaseSummaryInfo value)
        {
            string[] texts = value.Texts;
            var run = new List<KeyValuePair<string, IReadOnlyList<DxfTypedValue>>>();
            IReadOnlyList<DxfTypedValue> saved = texts[5].Length == 0 ? File.HeaderOf("$LASTSAVEDBY") : null;

            foreach (int i in DxfDatabaseSummaryInfo.HeaderTextOrder)
            {
                if (i == 5 && saved != null)
                {
                    run.Add(new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>("$LASTSAVEDBY", saved));
                    continue;
                }

                if (texts[i].Length > 0)
                {
                    run.Add(
                        new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>(
                            DxfDatabaseSummaryInfo.HeaderTexts[i],
                            new[] { new DxfTypedValue(1, DxfReader.InCaretForm(texts[i])) }
                        )
                    );
                }
            }

            foreach (KeyValuePair<string, string> property in value.CustomProperties)
            {
                run.Add(
                    new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>(
                        "$CUSTOMPROPERTYTAG",
                        new[] { new DxfTypedValue(1, DxfReader.InCaretForm(property.Key)) }
                    )
                );
                run.Add(
                    new KeyValuePair<string, IReadOnlyList<DxfTypedValue>>(
                        "$CUSTOMPROPERTY",
                        new[] { new DxfTypedValue(1, DxfReader.InCaretForm(property.Value)) }
                    )
                );
            }

            File.SetHeaderRun(DxfDatabaseSummaryInfo.SummaryVariables, run, new[] { "$DWGCODEPAGE" });
            HyperlinkBase = value.HyperlinkBase;
            DxfDBDictionary root = NamedObjectsDictionary;

            if (root != null && root.Contains("DWGPROPS"))
            {
                root.Remove("DWGPROPS");
            }
        }

        /// <summary>The XRECORD DWGPROPS of the named object dictionary; null where there is none.</summary>
        private DxfXrecord DwgProps()
        {
            DxfDBDictionary root = NamedObjectsDictionary;
            return root != null && root.Contains("DWGPROPS") ? root.GetAt("DWGPROPS") as DxfXrecord : null;
        }

        /// <summary>The value of the first group of a variable of the header; null where it has none.</summary>
        private string Header(string name)
        {
            IReadOnlyList<DxfTypedValue> groups = File.HeaderOf(name);
            return groups == null || groups.Count == 0 ? null : groups[0].Value.Trim();
        }

        /// <summary>Two handles in the order of their numbers, one that is none or not hexadecimal last.</summary>
        internal static int CompareHandles(string a, string b)
        {
            bool hasA = ulong.TryParse(a, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong x);
            bool hasB = ulong.TryParse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong y);

            if (hasA != hasB)
            {
                return hasA ? -1 : 1;
            }

            return hasA ? x.CompareTo(y) : string.CompareOrdinal(a, b);
        }
    }
}
