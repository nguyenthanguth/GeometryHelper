using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The layer table of a DXF file, as AutoCAD's <c>LayerTable</c>: its layers in the order of the file, each a
    /// <see cref="DxfLayerTableRecord"/>, found by name and added to.
    /// </summary>
    /// <remarks>
    /// <c>db.LayerTable.Add(new DxfLayerTableRecord { Name = "steel", ColorIndex = 1 })</c> adds the layer steel in red, with
    /// the linetype Continuous; <c>db.LayerTable["STEEL"]</c> finds it. A layer an entity is set on that the table does not
    /// list is added to it too, as <see cref="DxfEntity.Layer"/> says.
    /// </remarks>
    public sealed class DxfLayerTable : DxfSymbolTable, IEnumerable<DxfLayerTableRecord>
    {
        private readonly DxfFile _file;

        // The layers by name, letters of either case the same, the first of the table where two have one: made when a layer
        // is first looked up by name and made again once the file's layers have changed, so that a lookup does not read the
        // name of every layer of the table (2 000 layers: 0.4 ms for a lookup by scanning, 20 ns by the index).
        private NameIndex _named;

        internal DxfLayerTable(DxfFile file, DxfItem item)
            : base(item)
        {
            _file = file;
        }

        /// <summary>The layers by name as they stood under a token of the file's layers and a list of its records, good while both are the same.</summary>
        private sealed class NameIndex
        {
            internal NameIndex(object token, List<DxfItem> items, Dictionary<string, DxfLayerTableRecord> layers)
            {
                Token = token;
                Items = items;
                Count = items.Count;
                Layers = layers;
            }

            internal object Token { get; }

            internal List<DxfItem> Items { get; }

            internal int Count { get; }

            internal Dictionary<string, DxfLayerTableRecord> Layers { get; }
        }

        /// <summary>The layers by name where they stand for the table as it is now; null where the table has changed since they were made.</summary>
        private NameIndex KeptNames()
        {
            NameIndex index = Volatile.Read(ref _named);
            List<DxfItem> items = _file.TableItems("LAYER");

            return
                index != null
                && ReferenceEquals(index.Token, _file.LayersToken)
                && ReferenceEquals(index.Items, items)
                && index.Count == items.Count
                ? index
                : null;
        }

        /// <summary>The layers by name, made again where the table has changed since they were made.</summary>
        private Dictionary<string, DxfLayerTableRecord> Named()
        {
            NameIndex index = KeptNames();

            if (index != null)
            {
                return index.Layers;
            }

            // The token is taken before the layers are read, so that a change in between makes the next lookup read them again.
            object token = _file.LayersToken;
            List<DxfItem> items = _file.TableItems("LAYER");
            DxfItem[] records = items.ToArray();
            var layers = new Dictionary<string, DxfLayerTableRecord>(records.Length, StringComparer.OrdinalIgnoreCase);

            foreach (DxfItem item in records)
            {
                DxfLayerTableRecord layer = DxfLayerTableRecord.Of(item);
                string name = layer.Name;

                if (name != null && !layers.ContainsKey(name))
                {
                    layers.Add(name, layer);
                }
            }

            // Filled whole before it is kept, so that a lookup of another thread never meets it half filled.
            Volatile.Write(ref _named, new NameIndex(token, items, layers));
            return layers;
        }

        /// <summary>The first layer of a name, letters of either case the same; null where there is none.</summary>
        private protected override DxfSymbolTableRecord Find(string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            return Named().TryGetValue(key.Trim(), out DxfLayerTableRecord layer) ? layer : null;
        }

        /// <summary>
        /// Gets the layer of a name, letters of either case the same.
        /// </summary>
        /// <param name="key">The name.</param>
        /// <returns>The layer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the table has no layer of the name.</exception>
        public new DxfLayerTableRecord this[string key] => (DxfLayerTableRecord)base[key];

        /// <summary>Gets an enumerator over the layers, in the order of the file, those added after them.</summary>
        /// <returns>The enumerator.</returns>
        public new IEnumerator<DxfLayerTableRecord> GetEnumerator()
        {
            foreach (DxfItem item in _file.TableItems("LAYER").ToArray())
            {
                yield return DxfLayerTableRecord.Of(item);
            }
        }

        IEnumerator<DxfLayerTableRecord> IEnumerable<DxfLayerTableRecord>.GetEnumerator() => GetEnumerator();

        private protected override IEnumerable<DxfSymbolTableRecord> Records()
        {
            foreach (DxfLayerTableRecord record in this)
            {
                yield return record;
            }
        }

        private protected override void AddRecord(DxfSymbolTableRecord record)
        {
            if (!(record is DxfLayerTableRecord layer))
            {
                throw new ArgumentException(
                    "The layer table takes a DxfLayerTableRecord, and was given a " + record.GetType().Name + ".",
                    "value"
                );
            }

            NameIndex before = KeptNames();
            layer.AddTo(_file);

            // A layer added changes no other layer's name, so the layers by name that stood for the table stand for it with the
            // new one in them: 2 000 layers added one by one do not make the index 2 000 times.
            List<DxfItem> items = _file.TableItems("LAYER");

            if (before != null && ReferenceEquals(before.Items, items) && items.Count == before.Count + 1)
            {
                string name = layer.Name;

                if (name != null && !before.Layers.ContainsKey(name))
                {
                    before.Layers.Add(name, layer);
                }

                Volatile.Write(ref _named, new NameIndex(_file.LayersToken, items, before.Layers));
            }
        }

        /// <summary>
        /// Works out which layers are in use, as AutoCAD's <c>GenerateUsageData</c> does before <c>IsUsed</c> is read: the layers
        /// every entity is on, in one walk of the drawing, kept until the drawing next changes;
        /// <see cref="DxfLayerTableRecord.IsUsed"/> works them out itself where they are not kept.
        /// </summary>
        public void GenerateUsageData() => _file.LayersDrawnOn();

        /// <summary>
        /// Erases layers, each as <see cref="DxfLayerTableRecord.Erase"/> erases one, but together: the drawing is read once for
        /// the layers its entities are on and once for the objects that point at any of them, where erasing them one by one reads
        /// it twice for each layer (300 layers in a drawing of 200 000 lines: 44 s one by one, 0.19 s together). The file written is the
        /// one erasing them one by one in any order gives.
        /// </summary>
        /// <param name="layers">The layers of this table to erase, each once.</param>
        /// <exception cref="ArgumentNullException">Thrown when the sequence, or a layer in it, is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a layer is one of another drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown, with no layer erased: first, for the first layer in the order given
        /// that <see cref="DxfLayerTableRecord.Erase"/> refuses for what is known of the layer itself (one in no file or erased
        /// already, layer 0, Defpoints, the current layer, one an entity is on) or that is given twice; then, those all passing,
        /// for the first layer in that order that an object of the file points at, as a viewport that freezes it.</exception>
        public void Erase(IEnumerable<DxfLayerTableRecord> layers)
        {
            if (layers == null)
            {
                throw new ArgumentNullException(nameof(layers));
            }

            var given = new List<DxfLayerTableRecord>();
            var seen = new HashSet<DxfLayerTableRecord>();

            foreach (DxfLayerTableRecord layer in layers)
            {
                if (layer == null)
                {
                    throw new ArgumentNullException(nameof(layers), "A layer to erase is null.");
                }

                if (layer.Item != null && layer.Item.File != _file)
                {
                    throw new ArgumentException(
                        "The layer " + layer.Name + " is not a layer of this drawing.",
                        nameof(layers)
                    );
                }

                layer.CheckErasable();

                if (!seen.Add(layer))
                {
                    throw new InvalidOperationException("The layer " + layer.Name + " is given to erase twice.");
                }

                given.Add(layer);
            }

            HashSet<string> pointed = _file.PointedAtHandles(given.Select(layer => layer.Handle));

            foreach (DxfLayerTableRecord layer in given)
            {
                if ((layer.Handle != null && pointed.Contains(layer.Handle)) || layer.FrozenByName())
                {
                    throw layer.Pointed();
                }
            }

            foreach (DxfLayerTableRecord layer in given)
            {
                _file.RemoveTableRecord(layer.Item, "LAYER");
            }
        }

        /// <summary>
        /// Erases those of the layers given that <see cref="DxfLayerTableRecord.Erase"/> does not refuse, and leaves the rest,
        /// together, as <see cref="Erase(IEnumerable{DxfLayerTableRecord})"/> erases them but without refusing all for one: the
        /// drawing is read once for the layers its entities are on and once for the objects that point at any of them. The file
        /// written is the one erasing them one by one in any order gives.
        /// </summary>
        /// <param name="layers">The layers of this table to erase, those it keeps, erased already or given twice left alone.</param>
        /// <returns>How many were erased.</returns>
        internal int EraseUnreferenced(IEnumerable<DxfLayerTableRecord> layers)
        {
            var given = new List<DxfLayerTableRecord>();
            var seen = new HashSet<DxfItem>();

            foreach (DxfLayerTableRecord layer in layers)
            {
                if (layer.Item == null || layer.Item.File != _file || !seen.Add(layer.Item))
                {
                    continue;
                }

                try
                {
                    layer.CheckErasable();
                    given.Add(layer);
                }
                catch (InvalidOperationException) { }
            }

            HashSet<string> pointed = _file.PointedAtHandles(given.Select(layer => layer.Handle));
            int erased = 0;

            foreach (DxfLayerTableRecord layer in given)
            {
                if ((layer.Handle == null || !pointed.Contains(layer.Handle)) && !layer.FrozenByName())
                {
                    _file.RemoveTableRecord(layer.Item, "LAYER");
                    erased++;
                }
            }

            return erased;
        }
    }

    /// <summary>
    /// A layer of a DXF file, as AutoCAD's <c>LayerTableRecord</c>: its name, the colour, linetype and lineweight its
    /// entities take where they say BYLAYER, and whether it is off, frozen, locked and plotted.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A layer of the file is read from its LAYER record and changed by its setters, its record written anew, every other
    /// group kept as it was; a setter given the value its getter gives changes nothing. The layer steel in red, turned off,
    /// is written as the colour -1: it is <see cref="ColorIndex"/> 1 and <see cref="IsOff"/> true.
    /// </para>
    /// <para>
    /// A layer made in code is in the colour 7, with the linetype Continuous, its lineweight the default, on, thawed,
    /// unlocked and plotted (not plotted where named Defpoints) until it is given others, and is written when it is added to a
    /// <see cref="DxfLayerTable"/>.
    /// </para>
    /// <para>
    /// A layer of a file is renamed by its <see cref="DxfSymbolTableRecord.Name"/>, every reference to it with it, and erased
    /// by <see cref="Erase"/> where nothing is drawn on it: the layer steel renamed Steel_S355 has every entity of it, in model
    /// space, paper space and the blocks, its vertices and attributes among them, on Steel_S355, and <c>$CLAYER</c> too where
    /// it was the current layer.
    /// </para>
    /// </remarks>
    public sealed class DxfLayerTableRecord : DxfSymbolTableRecord
    {
        // The groups of AcDbLayerTableRecord in the order AutoCAD writes them, after AcDbSymbolTableRecord.
        internal static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 100, 2, 70, 62, 420, 430, 6, 290, 370, 390, 347 }
        );

        // The sections whose records name a layer by name.
        private static readonly string[] Naming = { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" };

        private const string DescriptionApplication = "AcAecLayerStandard";
        private const string TransparencyApplication = "AcCmTransparency";

        private int _colour = 7;
        private int? _trueColour;
        private string _colourName;
        private string _linetype = "Continuous";
        private DxfLineWeight _lineWeight = DxfLineWeight.ByLineWeightDefault;
        private bool _off;
        private bool _frozen;
        private bool _locked;
        private bool _plotted = true;
        private bool _frozenInNewViewports;

        /// <summary>
        /// Initializes a layer made in code, to be added to a <see cref="DxfLayerTable"/> with its <see cref="DxfSymbolTableRecord.Name"/> given.
        /// </summary>
        public DxfLayerTableRecord() { }

        private DxfLayerTableRecord(DxfItem item)
            : base(item) { }

        /// <summary>
        /// Gets or sets the colour of the layer (group 62), as AutoCAD's <c>Color</c> by its index: 1 to 255, whether the layer
        /// is on or off; 7 where the record gives none or one outside that.
        /// </summary>
        /// <value>Set, from 1 to 255: the colour of the layer from then on, a true colour (420) and the name of its book (430)
        /// taken out; the layer stays on or off as it was.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the colour set is not from 1 to 255.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public int ColorIndex
        {
            get
            {
                if (Item == null)
                {
                    return _colour;
                }

                int raw = Whole(62, 7);
                int colour = raw == int.MinValue ? 7 : Math.Abs(raw);
                return colour >= 1 && colour <= 255 ? colour : 7;
            }
            set
            {
                if (Item != null && value == ColorIndex && !TrueColor.HasValue)
                {
                    return;
                }

                if (value < 1 || value > 255)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The colour of a layer is an AutoCAD colour index from 1 to 255."
                    );
                }

                SetIndex(value);
                TrueColor = null;
            }
        }

        private void SetIndex(int value)
        {
            if (Item == null)
            {
                _colour = value;
            }
            else if (value != ColorIndex)
            {
                Set(62, (IsOff ? -value : value).ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Gets or sets the colour of the layer, as AutoCAD's <c>Color</c>: its true colour (420, its book's name 430) where it
        /// has one, else the colour of its index (62), whether the layer is on or off. It agrees with <see cref="ColorIndex"/>
        /// and <see cref="TrueColor"/>; a true colour carries the index nearest it, as <see cref="DxfColor.FromRgb"/> gives it.
        /// </summary>
        /// <value>Set, a colour of the index, which takes out a true colour, or a true colour, written with the index nearest it.</value>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is by layer, by block or another a layer does not take.</exception>
        /// <exception cref="InvalidOperationException">Thrown when a true colour is set in a file older than R2004
        /// (AC1018). Thrown when the layer is erased.</exception>
        public DxfColor Color
        {
            get
            {
                int? colour = TrueColor;
                return colour.HasValue
                    ? DxfColor.OfRgb(colour.Value, Item == null ? _colourName : Item.File.ValueOf(Item, 430))
                    : DxfColor.OfIndex(ColorIndex);
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (value.Equals(Color))
                {
                    return;
                }

                if (value.ColorMethod != DxfColorMethod.ByAci && value.ColorMethod != DxfColorMethod.ByColor)
                {
                    throw new ArgumentException(
                        "A layer is of a colour of the index or a true colour: " + value.ColorMethod + " is neither.",
                        nameof(value)
                    );
                }

                TrueColor = value.IsByColor ? value.ColorValue : (int?)null;

                if (Item == null)
                {
                    _colourName = value.IsByColor ? value.ColorName : null;
                }
                else
                {
                    Set(430, value.IsByColor ? value.ColorName : null);
                }

                SetIndex(value.ColorIndex);
            }
        }

        /// <summary>
        /// Gets or sets the colour of the layer as red, green and blue (group 420), 0xRRGGBB; null where it has none.
        /// </summary>
        /// <value>Set, from 0 to 0xFFFFFF; null takes it out.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the colour set is below 0 or above 0xFFFFFF.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file older than R2004 (AC1018), which has
        /// no true colours. Thrown when the layer is erased.</exception>
        public int? TrueColor
        {
            get
            {
                if (Item == null)
                {
                    return _trueColour;
                }

                string text = Item.File.ValueOf(Item, 420);
                return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int colour)
                    ? colour & 0xFFFFFF
                    : (int?)null;
            }
            set
            {
                if (Item != null && value == TrueColor)
                {
                    return;
                }

                if (value.HasValue && (value.Value < 0 || value.Value > 0xFFFFFF))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "A true colour is red, green and blue, 0 to 0xFFFFFF."
                    );
                }

                if (Item == null)
                {
                    _trueColour = value;
                    _colourName = null;
                }
                else if (value != TrueColor)
                {
                    Since(1018, "true colours", "R2004 (AC1018)", value.HasValue && !Item.File.TakesTrueColours);
                    Set(420, value?.ToString(CultureInfo.InvariantCulture));
                    Set(430, null);
                }
            }
        }

        /// <summary>
        /// Gets or sets the name of the layer's linetype (group 6), as the file spells it; Continuous where the record gives none.
        /// </summary>
        /// <value>Set, a linetype of the file's linetype table, letters of either case the same.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when set on a layer of a file whose linetype table does not list it.</exception>
        public string LinetypeName
        {
            get
            {
                if (Item == null)
                {
                    return _linetype;
                }

                string name = DxfReader.NameOf(Item.File.ValueOf(Item, 6) ?? string.Empty);
                return name.Length == 0 ? "Continuous" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (Item == null)
                {
                    _linetype = value;
                }
                else if (!string.Equals(value, LinetypeName, StringComparison.Ordinal))
                {
                    if (!Item.File.LinetypeListed(value))
                    {
                        throw new ArgumentException(
                            "The linetype " + value + " is not in the file's linetype table.",
                            nameof(value)
                        );
                    }

                    Set(6, value);
                }
            }
        }

        /// <summary>
        /// Gets or sets the lineweight of the layer (group 370); <see cref="DxfLineWeight.ByLineWeightDefault"/> where the
        /// record gives none.
        /// </summary>
        /// <value>Set, one of AutoCAD's weights, the default, or by layer or by block, which AutoCAD 2021 takes of a layer
        /// too and writes as -1 and -2.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file older than R2000 (AC1015), which has
        /// no lineweights. Thrown when the layer is erased.</exception>
        public DxfLineWeight LineWeight
        {
            get => Item == null ? _lineWeight : (DxfLineWeight)Whole(370, -3);
            set
            {
                // The weight it has changes nothing, whatever the file holds.
                if (Item != null && value == LineWeight)
                {
                    return;
                }

                if (
                    value != DxfLineWeight.ByLayer
                    && value != DxfLineWeight.ByBlock
                    && value != DxfLineWeight.ByLineWeightDefault
                    && !DxfShape.IsLineweight((int)value)
                )
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The lineweight of a layer is one of AutoCAD's, or the default."
                    );
                }

                if (Item == null)
                {
                    _lineWeight = value;
                }
                else if (value != LineWeight)
                {
                    Since(1015, "lineweights", "R2000 (AC1015)", true);
                    Set(370, ((int)value).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the layer is turned off, which the table writes as a colour below nought: its entities are not
        /// drawn, and are still regenerated.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public bool IsOff
        {
            get => Item == null ? _off : Whole(62, 7) < 0;
            set
            {
                if (Item == null)
                {
                    _off = value;
                }
                else if (value != IsOff)
                {
                    int colour = ColorIndex;
                    Set(62, (value ? -colour : colour).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        /// <summary>Gets or sets whether the layer is frozen (flag 1 of group 70): its entities are not drawn.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public bool IsFrozen
        {
            get => Item == null ? _frozen : (Flags & 1) != 0;
            set
            {
                if (Item == null)
                {
                    _frozen = value;
                }
                else if (value != IsFrozen)
                {
                    SetFlag(1, value);
                }
            }
        }

        /// <summary>Gets or sets whether the layer is locked (flag 4 of group 70): its entities are drawn and cannot be changed in AutoCAD.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public bool IsLocked
        {
            get => Item == null ? _locked : (Flags & 4) != 0;
            set
            {
                if (Item == null)
                {
                    _locked = value;
                }
                else if (value != IsLocked)
                {
                    SetFlag(4, value);
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the layer is plotted (group 290); true where the record does not say, except for
        /// <c>Defpoints</c> (letters of either case the same), which AutoCAD 2021 never plots and whose plot flag cannot be
        /// turned on.
        /// </summary>
        /// <value>
        /// Set on <c>Defpoints</c>, <see langword="true"/> is ignored so the layer stays unplotted (group 290 written as 0 from
        /// R2000 on), matching AutoCAD 2021 and avoiding the "Invalid AcDbLayerTableRecord plot flag for DEFPOINTS layer" error
        /// on open.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when set false in a file older than R2000 (AC1015), which
        /// plots every layer. Thrown when the layer is erased.</exception>
        public bool IsPlottable
        {
            get => !IsDefpoints(Name) && (Item == null ? _plotted : Whole(290, 1) != 0);
            set
            {
                if (value && IsDefpoints(Name))
                {
                    return;
                }

                if (Item == null)
                {
                    _plotted = value;
                }
                else if (value != IsPlottable)
                {
                    Since(1015, "layers left out of plotting", "R2000 (AC1015)", !value);
                    Set(290, value ? "1" : "0");
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the layer is frozen in each viewport made from now on (flag 2 of group 70), as AutoCAD's
        /// <c>ViewportVisibilityDefault</c>, its VPDFLT: true where new viewports freeze it.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public bool ViewportVisibilityDefault
        {
            get => Item == null ? _frozenInNewViewports : (Flags & 2) != 0;
            set
            {
                if (Item == null)
                {
                    _frozenInNewViewports = value;
                }
                else if (value != ViewportVisibilityDefault)
                {
                    SetFlag(2, value);
                }
            }
        }

        /// <summary>
        /// Marks the layer as one an external reference brings, as AutoCAD writes the layers of an external reference into the
        /// drawing that attaches it: flag 16 of group 70 where it comes from one, and 32 as well where that reference is
        /// resolved; AutoCAD 2021 writes 48 for the layer <c>grid|WALL</c> of a drawing attached and loaded, and 16 once it is
        /// unloaded.
        /// </summary>
        /// <remarks>
        /// A layer made in code is marked before it is added, so that its table takes its name: <c>new DxfLayerTableRecord {
        /// Name = "grid|WALL" }</c> marked dependent and resolved is written <c>2 grid|WALL, 70 48</c>. Its linetype is one of
        /// the table's, <c>grid|DASHED</c> marked the same way, or Continuous. Its name and the marks agree: a layer named
        /// with a | is dependent, and one without is not.
        /// </remarks>
        /// <param name="dependent">Whether the layer comes from an external reference (flag 16).</param>
        /// <param name="resolved">Whether that reference is resolved (flag 32); only where it is dependent.</param>
        /// <exception cref="ArgumentException">Thrown when the layer is resolved and not dependent, or its name has a | in it and
        /// it is not dependent, or none and it is.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public void SetDependent(bool dependent, bool resolved)
        {
            int bits = Dependence(dependent, resolved);

            if (Item == null)
            {
                MadeDependence = bits;
            }
            else if ((Flags & 48) != bits)
            {
                Set(70, ((Flags & ~48) | bits).ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Gets or sets the description of the layer, as AutoCAD's <c>Description</c>, kept as AutoCAD keeps it: the second 1000
        /// of the layer's extended data of the application <c>AcAecLayerStandard</c>, after an empty one; empty where it has none.
        /// </summary>
        /// <value>
        /// Set, written as <c>1001 AcAecLayerStandard, 1000, 1000 Columns of grid A</c>, the application added to the table of
        /// applications where it lacks it; an empty description takes the application's data out. The description the layer
        /// has changes nothing.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the description set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the description set has a line break in it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public string Description
        {
            get
            {
                IReadOnlyList<DxfTypedValue> data = GetXDataForApplication(DescriptionApplication);
                int texts = 0;

                for (int i = 1; data != null && i < data.Count; i++)
                {
                    if (data[i].TypeCode == 1000 && ++texts == 2)
                    {
                        return data[i].Value;
                    }
                }

                return string.Empty;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (string.Equals(value, Description, StringComparison.Ordinal))
                {
                    return;
                }

                XData =
                    value.Length == 0
                        ? new[] { new DxfTypedValue(1001, DescriptionApplication) }
                        : new[]
                        {
                            new DxfTypedValue(1001, DescriptionApplication),
                            new DxfTypedValue(1000, string.Empty),
                            new DxfTypedValue(1000, value),
                        };
            }
        }

        /// <summary>
        /// Gets or sets how much the layer's entities by layer let show through them, as AutoCAD's <c>Transparency</c>, kept as
        /// AutoCAD keeps it: the 1071 of the layer's extended data of the application <c>AcCmTransparency</c>, 0x020000TT; solid,
        /// the alpha 255, where it has none or its 1071 is 0 (as AutoCAD 2021 writes when restoring a layer state).
        /// </summary>
        /// <value>
        /// Set, an alpha: the 50 per cent of AutoCAD's dialog, <c>new DxfTransparency(127)</c>, is written as
        /// <c>1001 AcCmTransparency, 1071 33554559</c>; solid takes the application's data out. The transparency the layer has
        /// changes nothing.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the transparency set is by layer, by block or an error value, which
        /// a layer does not take.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased, or a transparency other than solid is set
        /// on a layer of a file older than R2004 (AC1018), which has none.</exception>
        public DxfTransparency Transparency
        {
            get
            {
                IReadOnlyList<DxfTypedValue> data = GetXDataForApplication(TransparencyApplication);

                for (int i = 1; data != null && i < data.Count; i++)
                {
                    if (
                        data[i].TypeCode == 1071
                        && int.TryParse(
                            data[i].Value.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int value
                        )
                    )
                    {
                        DxfTransparency transparency = DxfTransparency.OfValue(value);
                        return transparency.IsByAlpha ? transparency : new DxfTransparency(255);
                    }
                }

                return new DxfTransparency(255);
            }
            set
            {
                if (value == Transparency)
                {
                    return;
                }

                if (!value.IsByAlpha)
                {
                    throw new ArgumentException(
                        "A layer's transparency is by alpha, from 0 clear to 255 solid: " + value + " is not.",
                        nameof(value)
                    );
                }

                if (Item != null && !value.IsSolid)
                {
                    Since(1018, "transparency", "R2004 (AC1018)", true);
                }

                XData = value.IsSolid
                    ? new[] { new DxfTypedValue(1001, TransparencyApplication) }
                    : new[]
                    {
                        new DxfTypedValue(1001, TransparencyApplication),
                        new DxfTypedValue(1071, value.Value.ToString(CultureInfo.InvariantCulture)),
                    };
            }
        }

        /// <summary>
        /// Gets or sets the name of the plot style of the layer, as AutoCAD's <c>PlotStyleName</c>: the entry of the drawing's plot
        /// style names (ACAD_PLOTSTYLENAME) its group 390 points at, as Normal; empty where it points at none or the layer is
        /// made in code and not added yet. A drawing plotted by colour (<see cref="DxfDatabase.PlotStyleMode"/>) names its
        /// plot styles by the layer's colour (Color_30 for the colour 30), which the record does not keep: the entry it
        /// points at is still Normal there.
        /// </summary>
        /// <value>Set, a name of the dictionary of plot style names, as Normal, written as the handle of its entry; the name the layer has changes nothing.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing's dictionary of plot style names has no entry of the name set.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased or in no file, when the drawing plots by colour
        /// (<see cref="DxfDatabase.PlotStyleMode"/>), as AutoCAD answers ePlotStyleInColorDependentMode, or when the file is older than
        /// R2000 (AC1015), which has no plot styles of layers.</exception>
        public string PlotStyleName
        {
            get
            {
                string handle = Item?.File.ValueOf(Item, 390)?.Trim();
                DxfDBDictionary names = Item?.File.Database?.PlotStyleNameDictionary;

                if (string.IsNullOrEmpty(handle) || names == null)
                {
                    return string.Empty;
                }

                foreach (DxfDBDictionaryEntry entry in names)
                {
                    if (entry.Value != null && DxfDatabase.SameHandle(entry.Value.Handle, handle))
                    {
                        return entry.Key;
                    }
                }

                return string.Empty;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (Item == null || IsErased)
                {
                    throw new InvalidOperationException("The layer is in no file, or erased, and takes no plot style.");
                }

                Since(1015, "plot styles of layers", "R2000 (AC1015)", true);

                if (Item.File.Database == null || Item.File.Database.PlotStyleMode)
                {
                    throw new InvalidOperationException(
                        "The drawing plots by colour, and a layer takes no plot style of its own, as AutoCAD answers ePlotStyleInColorDependentMode."
                    );
                }

                DxfDBDictionary names = Item.File.Database.PlotStyleNameDictionary;
                DxfDBObject entry = names != null && names.Contains(value.Trim()) ? names.GetAt(value.Trim()) : null;

                if (entry?.Handle == null)
                {
                    throw new ArgumentException(
                        "The drawing has no plot style named " + value.Trim() + ".",
                        nameof(value)
                    );
                }

                if (!DxfDatabase.SameHandle(Item.File.ValueOf(Item, 390)?.Trim(), entry.Handle))
                {
                    Set(390, entry.Handle);
                }
            }
        }

        /// <summary>
        /// Gets whether the layer is in use, as AutoCAD's <c>IsUsed</c> after <see cref="DxfLayerTable.GenerateUsageData"/>:
        /// layer 0, Defpoints and the current layer (<c>$CLAYER</c>) always; any other where an entity is on it, in model space,
        /// paper space or a block, a vertex or an attribute among them, those added since the drawing was opened too. The layers
        /// in use are worked out in one walk of the drawing and kept until it next changes, so that reading it for 400 layers
        /// walks it once; false for a layer made in code.
        /// </summary>
        public bool IsUsed => Item != null && (IsKept(Name) || Item.File.LayersDrawnOn().Contains(Name));

        /// <summary>
        /// Gets whether the layer looks otherwise in some viewport, as AutoCAD's <c>HasOverrides</c>: whether an XRECORD of its
        /// extension dictionary that AutoCAD keeps overrides in (ADSK_XREC_LAYER_COLOR_OVR, ADSK_XREC_LAYER_LINETYPE_OVR,
        /// ADSK_XREC_LAYER_LINEWT_OVR, ADSK_XREC_LAYER_ALPHA_OVR, ADSK_XREC_LAYER_PLOTSTYLE_OVR) names a viewport.
        /// </summary>
        public bool HasOverrides => DxfLayerViewportProperties.Overrides(this).Count > 0;

        /// <summary>Gets whether the layer looks otherwise in a viewport, as AutoCAD's <c>HasViewportOverrides</c>.</summary>
        /// <param name="viewport">The viewport.</param>
        /// <returns>Whether it does.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the viewport is null.</exception>
        public bool HasViewportOverrides(DxfViewport viewport)
        {
            if (viewport == null)
            {
                throw new ArgumentNullException(nameof(viewport));
            }

            return viewport.Handle != null
                && DxfLayerViewportProperties
                    .Overrides(this)
                    .Exists(o => DxfDatabase.SameHandle(o.Key, viewport.Handle));
        }

        /// <summary>
        /// Gets how the layer looks in a viewport, as AutoCAD's <c>GetViewportOverrides</c>: its colour, linetype, lineweight and
        /// transparency there, each the override the layer's extension dictionary keeps for the viewport, else the layer's own.
        /// </summary>
        /// <param name="viewport">The viewport.</param>
        /// <returns>The properties, read when asked for.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the viewport is null.</exception>
        public DxfLayerViewportProperties GetViewportOverrides(DxfViewport viewport)
        {
            if (viewport == null)
            {
                throw new ArgumentNullException(nameof(viewport));
            }

            return new DxfLayerViewportProperties(this, viewport);
        }

        /// <summary>
        /// Takes out every override of the layer in the viewports, as AutoCAD's <c>RemoveAllOverrides</c>: the XRECORDs of its
        /// extension dictionary that hold them, each with its entry; nothing where it has none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public void RemoveAllOverrides()
        {
            if (IsErased)
            {
                throw new InvalidOperationException("The layer " + Name + " is erased, and is not changed.");
            }

            DxfDBDictionary dictionary = ExtensionDictionary;

            foreach (string key in DxfLayerViewportProperties.Keys)
            {
                if (dictionary != null && dictionary.Contains(key))
                {
                    dictionary.Remove(key);
                }
            }
        }

        /// <summary>
        /// Takes out the overrides of the layer in one viewport, as AutoCAD's <c>RemoveViewportOverrides</c>: the viewport's list
        /// of each XRECORD that holds one, an XRECORD left with none taken out with its entry; those of the other viewports kept.
        /// Nothing where it has none there.
        /// </summary>
        /// <param name="viewport">The viewport.</param>
        /// <exception cref="ArgumentNullException">Thrown when the viewport is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the layer is erased.</exception>
        public void RemoveViewportOverrides(DxfViewport viewport)
        {
            if (viewport == null)
            {
                throw new ArgumentNullException(nameof(viewport));
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The layer " + Name + " is erased, and is not changed.");
            }

            DxfLayerViewportProperties.Forget(this, viewport.Handle);
        }

        /// <summary>
        /// Erases the layer from its table, as AutoCAD's <c>Erase</c> of a layer no entity is on: its LAYER record taken out, the
        /// table's count lowered by one, its handle not given again and what it owned, as its extension dictionary, removed with
        /// it when the file is saved.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the layer is in no file or is erased already; when it is layer
        /// 0, Defpoints or the current layer, which AutoCAD keeps; when an entity is on it (<see cref="IsUsed"/>); or when an
        /// object of the file points at it, as a viewport that freezes it (by handle, or by name in a file before R2000).</exception>
        public override void Erase()
        {
            CheckErasable();

            if (Item.File.PointedAt(Handle) || FrozenByName())
            {
                throw Pointed();
            }

            Item.File.RemoveTableRecord(Item, "LAYER");
        }

        /// <summary>
        /// Erases a layer whose entities are gone or moved, as AutoCAD's LAYDEL and LAYMRG do: as <see cref="Erase"/>, but a
        /// layer that only what is kept of a DWG names, as a layer named in extended data, goes too.
        /// </summary>
        internal void EraseEmptied()
        {
            CheckErasable();

            if (Item.File.PointedAtByRecords(Handle) || FrozenByName())
            {
                throw Pointed();
            }

            Item.File.RemoveTableRecord(Item, "LAYER");
        }

        /// <summary>The refusals of <see cref="Erase"/> that need no reading of the objects of the file: a layer in no file or erased already, one AutoCAD keeps, one an entity is on.</summary>
        internal void CheckErasable()
        {
            if (Item == null)
            {
                throw new InvalidOperationException("The layer " + Name + " is in no file to be erased from.");
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The layer " + Name + " is erased already.");
            }

            string name = Name;

            if (IsKept(name))
            {
                throw new InvalidOperationException(
                    "The layer " + name + " is layer 0, Defpoints or the current layer, which AutoCAD keeps."
                );
            }

            if (IsUsed)
            {
                throw new InvalidOperationException(
                    "The layer "
                        + name
                        + " has entities on it, and is not erased, as AutoCAD erases a layer only when nothing is on it."
                );
            }
        }

        /// <summary>The refusal of <see cref="Erase"/> for a layer an object of the file points at, or a viewport of a file before R2000 freezes by its name.</summary>
        internal InvalidOperationException Pointed() =>
            new InvalidOperationException(
                "The layer "
                    + Name
                    + " is pointed at by an object of the file, as a viewport that freezes it, and is not erased."
            );

        /// <summary>
        /// Renames the layer with every reference to it: its LAYER record's 2; each group 8 of the entities of model space, paper
        /// space and the blocks, their BLOCK, ENDBLK, vertices and attributes among them, and of the objects that name a layer,
        /// as a layer filter, an XRECORD's own data aside; each 1003 of extended data; and <c>$CLAYER</c>.
        /// </summary>
        private protected override void Rename(string name)
        {
            DxfSymbolTable.CheckRename(name, "value");
            string old = Name;

            // Layer 0 keeps its name; Defpoints is renamed, as AutoCAD 2021's -RENAME and entmod rename it.
            if (old == "0")
            {
                throw new InvalidOperationException("The layer " + old + " is not renamed, as AutoCAD keeps its name.");
            }

            if (IsDependent)
            {
                throw new InvalidOperationException(
                    "The layer " + old + " comes from an external reference, and is renamed in its own drawing."
                );
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The layer " + old + " is erased, and is not changed.");
            }

            DxfFile file = Item.File;

            foreach (DxfItem other in file.TableItems("LAYER"))
            {
                if (
                    other != Item
                    && string.Equals(
                        DxfReader.NameOf(file.ValueOf(other, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ArgumentException(
                        "The layer table has a layer named " + name + " already, letters of either case the same.",
                        "value"
                    );
                }
            }

            bool current =
                file.Database != null && string.Equals(file.Database.Clayer, old, StringComparison.OrdinalIgnoreCase);

            if (file.Supports(1015) && IsDefpoints(name))
            {
                file.SetValues(
                    Item,
                    new[] { new KeyValuePair<int, string>(2, name), new KeyValuePair<int, string>(290, "0") },
                    Order,
                    false
                );
            }
            else
            {
                Set(2, name);
            }

            file.Rename(Naming, (type, code) => code == 8 && type != "XRECORD", 1003, old, name);

            if (current)
            {
                file.SetHeader("$CLAYER", new[] { new DxfTypedValue(8, name) });
            }

            GeometryHelperLog.Info(
                "DxfDatabase: the layer " + old + " was renamed " + name + ", with every entity on it."
            );
        }

        /// <summary>
        /// Whether a viewport of a file before R2000 freezes the layer by its name, in its extended data MVIEW: a file from R2000
        /// on names it by handle, which <see cref="DxfFile.PointedAt"/> finds.
        /// </summary>
        internal bool FrozenByName()
        {
            DxfDatabase database = Item.File.Database;

            if (database == null || Item.File.Supports(1015))
            {
                return false;
            }

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                foreach (DxfEntity entity in block)
                {
                    if (entity is DxfViewport viewport && viewport.IsLayerFrozenInViewport(this))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Whether a layer name is AutoCAD's Defpoints, letters of either case the same.</summary>
        internal static bool IsDefpoints(string name) =>
            string.Equals(name, "Defpoints", StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether a layer is one AutoCAD keeps whatever is on it: layer 0, Defpoints and the current layer.</summary>
        private bool IsKept(string name) =>
            name == "0"
            || IsDefpoints(name)
            || (
                Item.File.Database != null
                && string.Equals(Item.File.Database.Clayer, name, StringComparison.OrdinalIgnoreCase)
            );

        /// <summary>The object of a LAYER record, made once.</summary>
        internal static DxfLayerTableRecord Of(DxfItem item) =>
            item.Wrapper as DxfLayerTableRecord ?? (DxfLayerTableRecord)item.KeepWrapper(new DxfLayerTableRecord(item));

        /// <summary>Writes the layer made in code into a file's layer table, and stands for its record from then on.</summary>
        internal void AddTo(DxfFile file)
        {
            if (_lineWeight != DxfLineWeight.ByLineWeightDefault && !file.Supports(1015))
            {
                throw new ArgumentException(
                    "A DXF of version "
                        + (file.Version ?? "R12")
                        + " has no lineweights, which came with R2000 (AC1015).",
                    "value"
                );
            }

            if (_trueColour.HasValue && !file.TakesTrueColours)
            {
                throw new ArgumentException(
                    "A DXF of version "
                        + (file.Version ?? "R12")
                        + " has no true colours, which came with R2004 (AC1018).",
                    "value"
                );
            }

            if (!file.LinetypeListed(_linetype))
            {
                throw new ArgumentException(
                    "The linetype " + _linetype + " is not in the file's linetype table.",
                    "value"
                );
            }

            if (!Transparency.IsSolid && !file.Supports(1018))
            {
                throw new ArgumentException(
                    "A DXF of version "
                        + (file.Version ?? "R12")
                        + " has no transparency, which came with R2004 (AC1018).",
                    "value"
                );
            }

            DxfItem item = file.AddLayer(
                Name,
                (_off ? -_colour : _colour),
                _trueColour,
                _linetype,
                (int)_lineWeight,
                (_frozen ? 1 : 0) | (_frozenInNewViewports ? 2 : 0) | (_locked ? 4 : 0) | MadeDependence,
                _plotted && !IsDefpoints(Name)
            );

            if (item == null)
            {
                throw new InvalidOperationException("The file has no layer table to add the layer " + Name + " to.");
            }

            Bind(item);

            if (_trueColour.HasValue && !string.IsNullOrEmpty(_colourName))
            {
                Set(430, _colourName);
            }
        }

        private int Whole(int code, int fallback) =>
            int.TryParse(
                Item.File.ValueOf(Item, code)?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value
            )
                ? value
                : fallback;

        private void Set(int code, string value) =>
            Item.File.SetValues(Item, new[] { new KeyValuePair<int, string>(code, value) }, Order, false);

        private void SetFlag(int flag, bool on) =>
            Set(70, (on ? Flags | flag : Flags & ~flag).ToString(CultureInfo.InvariantCulture));

        private void Since(int version, string what, string since, bool needed)
        {
            if (needed && !Item.File.Supports(version))
            {
                throw new InvalidOperationException(
                    "A DXF of version "
                        + (Item.File.Version ?? "R12")
                        + " has no "
                        + what
                        + ", which came with "
                        + since
                        + "."
                );
            }
        }
    }
}
