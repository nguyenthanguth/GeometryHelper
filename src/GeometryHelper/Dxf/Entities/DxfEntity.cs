using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An entity of a DXF file, as AutoCAD's <c>Entity</c> is one of a drawing: what it is drawn on and with (its layer,
    /// colour, linetype, lineweight and whether it is shown), the block it is in, and its geometry as the library's shapes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each type of entity is a class of its own, named as AutoCAD names its own with Dxf in front: a LINE is a
    /// <see cref="DxfLine"/>; a type the library has no class for is a <see cref="DxfUnknownEntity"/>, kept as the file
    /// has it. An entity of a <see cref="DxfDatabase"/> is changed by setting its properties: its record is written anew,
    /// every group the change is not about kept as it was, and a property given the value it has changes nothing.
    /// </para>
    /// <para>
    /// An entity made in code, <c>new DxfLine(start, end) { Layer = "steel", ColorIndex = 1 }</c>, is added to a drawing by
    /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>, which gives it its handle and owner: the same object is
    /// the entity of the drawing from then on.
    /// </para>
    /// <para>
    /// The look is as AutoCAD reads it: an entity with no colour is <see cref="ColorIndex"/> 256, BYLAYER; with no linetype,
    /// <c>ByLayer</c>; with no lineweight, <see cref="DxfLineWeight.ByLayer"/>. Nothing is taken from a block: a LINE of a
    /// block on layer 0 is on layer 0.
    /// </para>
    /// </remarks>
    public abstract partial class DxfEntity : DxfDBObject
    {
        private static readonly IReadOnlyList<object> NoShapes = Array.AsReadOnly(new object[0]);

        private static readonly IReadOnlyList<int> NoOrder = Array.AsReadOnly(new int[0]);

        /// <summary>The object of a record of a file, the one that stands for it from now on.</summary>
        private protected DxfEntity(DxfItem item)
            : base(item) { }

        /// <summary>The object of a record of a file, which stands for it where <paramref name="bind"/> is true and is only read from it where false.</summary>
        private protected DxfEntity(DxfItem item, bool bind)
            : base(item, bind) { }

        /// <summary>
        /// An entity made in code from a shape, written as <see cref="DxfWriter"/> writes the shape, on layer 0 with no look of
        /// its own: <c>base(new GeoLine3(start, end))</c> is a LINE.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the shape is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the writer has no overload of Add for the shape, or writes it as more than one entity.</exception>
        private protected DxfEntity(object shape)
            : base(DxfFile.Detached(shape)) { }

        /// <summary>
        /// An entity made in code from its groups: its type, layer 0, then the groups given, which begin with its subclass
        /// marker, such as <c>base("RAY", new[] { new DxfTypedValue(100, "AcDbRay"), ... })</c>.
        /// </summary>
        private protected DxfEntity(string dxfName, IEnumerable<DxfTypedValue> groups)
            : base(DxfFile.Detached(dxfName, groups)) { }

        /// <summary>
        /// Gets the type of the entity as the file names it in its group 0, as AutoCAD's class names its <c>DxfName</c>:
        /// <c>LINE</c>, <c>LWPOLYLINE</c>, <c>INSERT</c>, <c>DIMENSION</c>, <c>ACAD_TABLE</c>, <c>REGION</c>.
        /// </summary>
        /// <value>
        /// The name the record is written under in the drawing's own version, which differs from one version to another where
        /// the kinds do: a 2D polyline of R2000 is an <c>LWPOLYLINE</c>, and the same drawing saved as R12 holds it as a
        /// <c>POLYLINE</c>. A class does not give one name: a <see cref="DxfPolyline2d"/>, a <see cref="DxfPolyline3d"/>, a
        /// <see cref="DxfPolygonMesh"/> and a <see cref="DxfPolyFaceMesh"/> are all <c>POLYLINE</c>, and every dimension class
        /// is <c>DIMENSION</c>. An entity made in code has the name its class is written under, before it is in a drawing.
        /// </value>
        public string DxfName => Item.Type;

        #region The look

        /// <summary>
        /// Gets or sets the layer the entity is on (group 8), as AutoCAD's <c>Layer</c>: the name as the layer table names
        /// it, the spaces around it taken off and its escapes (<c>\U+00E9</c>) read as letters; <c>0</c> where the record
        /// gives none.
        /// </summary>
        /// <value>
        /// Set, the name of a layer. One the layer table does not list, letters of either case the same, is added to it in the
        /// colour 7 with the linetype CONTINUOUS, and the log says so; an entity made in code is given its layer when it is
        /// added to a drawing. The vertices and end of a POLYLINE follow it.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name set is empty, has a space at either end, or has a control
        /// character or one of &lt; &gt; / " : ; ? * | = ` in it, which AutoCAD does not take in a name. A name with a | between
        /// other letters is taken where the drawing has a layer of its own of it, its flag 16 not set, as AutoCAD 2021 takes
        /// x|z; for an entity in no drawing it is taken, and the drawing it is added to has to have the record.</exception>
        /// <exception cref="InvalidOperationException">Thrown for a vertex or an attribute that was erased on its
        /// own.</exception>
        public string Layer
        {
            get
            {
                string layer = Item.Layer;
                string name = layer == null ? string.Empty : DxfReader.NameOf(layer);
                return name.Length == 0 ? "0" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!string.Equals(value, Layer, StringComparison.Ordinal))
                {
                    LookChanging();
                    Item.Layer = value;
                }
            }
        }

        /// <summary>
        /// Sets the layer of an entity of a drawing as <see cref="Layer"/> does, but leaves the parts that are on layers of
        /// their own (a vertex, a SEQEND) where they are: for giving an entity another name for its layer and back.
        /// </summary>
        internal void RenameLayer(string value)
        {
            if (!string.Equals(value, Layer, StringComparison.Ordinal))
            {
                LookChanging();
                Item.SetLayerOfHead(value);
            }
        }

        /// <summary>
        /// Gets or sets the colour of the entity (group 62), as AutoCAD's <c>ColorIndex</c>: 1 to 255 for a colour of AutoCAD's
        /// index, 0 for BYBLOCK and 256 for BYLAYER, which an entity that gives none has. An entity of a true colour has the
        /// index nearest it.
        /// </summary>
        /// <value>Set, from 0 to 256: the colour of the entity from then on, a true colour (420) and the name of its book (430)
        /// taken out. The vertices of a POLYLINE follow it, as AutoCAD keeps them, and so they do the
        /// linetype, lineweight, linetype scale, visibility, true colour and transparency; a face of a polyface mesh keeps a
        /// colour of its own.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the colour set is below 0 or above 256.</exception>
        /// <exception cref="InvalidOperationException">Thrown for a vertex or an attribute that was erased on its
        /// own.</exception>
        public int ColorIndex
        {
            get => Item.Colour ?? 256;
            set
            {
                bool coloured = Item.TrueColour.HasValue;

                if (value != ColorIndex || coloured)
                {
                    LookChanging();
                    Item.Colour = value;
                }

                if (coloured)
                {
                    Item.TrueColour = null;
                    Item.File.SetCommon(Item, 430, null);
                }
            }
        }

        /// <summary>
        /// Gets or sets the colour of the entity, as AutoCAD's <c>Color</c>: its true colour (group 420, its book's name 430)
        /// where it has one, else its colour index (62), BYLAYER where it gives none. It agrees with <see cref="ColorIndex"/>
        /// and <see cref="TrueColor"/>, which read the same groups; a true colour carries the index nearest it, as
        /// <see cref="DxfColor.FromRgb"/> gives it: orange, 0xFF8000, the index 30, whatever index the record writes beside it.
        /// </summary>
        /// <value>
        /// Set, BYLAYER, BYBLOCK or a colour of the index writes the index and takes out a true colour and its name; a true
        /// colour writes its red, green and blue (420) and the index nearest it (62), as AutoCAD writes one, and takes out a
        /// name. A colour equal to the one read changes nothing.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the colour set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the colour set is by pen, the foreground, a layer's off or frozen, or none, which an entity of DXF does not hold.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a true colour is set on one of a file older than R2004 (AC1018), or for a vertex or an attribute
        /// that was erased on its own.</exception>
        public DxfColor Color
        {
            get
            {
                int? colour = Item.TrueColour;

                if (colour.HasValue)
                {
                    return DxfColor.OfRgb(colour.Value, Item.File.CommonValueOf(Item, 430));
                }

                return DxfColor.OfIndex(ColorIndex);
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

                switch (value.ColorMethod)
                {
                    case DxfColorMethod.ByLayer:
                    case DxfColorMethod.ByBlock:
                    case DxfColorMethod.ByAci:
                        LookChanging();
                        TrueColor = null;
                        Item.File.SetCommon(Item, 430, null);
                        ColorIndex = value.ColorIndex;
                        break;
                    case DxfColorMethod.ByColor:
                        LookChanging();
                        TrueColor = value.ColorValue;
                        Item.File.SetCommon(Item, 430, null);
                        Item.Colour = value.ColorIndex;
                        break;
                    default:
                        throw new ArgumentException(
                            "An entity of DXF is by layer, by block, of the index or of a true colour: "
                                + value.ColorMethod
                                + " is none of them.",
                            nameof(value)
                        );
                }
            }
        }

        /// <summary>
        /// Gets or sets the colour of the entity as red, green and blue (group 420), 0xRRGGBB, which a CAD program draws in
        /// place of <see cref="ColorIndex"/>: 0xFF8000 is orange; null where it has none.
        /// </summary>
        /// <value>Set, from 0 to 0xFFFFFF; null takes it out.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the colour set is below 0 or above 0xFFFFFF.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a colour is set on one of a file older than R2004 (AC1018), which has no true colours, or for a
        /// vertex or an attribute that was erased on its own.</exception>
        public int? TrueColor
        {
            get
            {
                int? colour = Item.TrueColour;
                return colour.HasValue ? colour.Value & 0xFFFFFF : (int?)null;
            }
            set
            {
                if (value != TrueColor)
                {
                    LookChanging();
                    Item.TrueColour = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets the name of the linetype of the entity (group 6), as AutoCAD's <c>Linetype</c>: <c>DASHED</c>,
        /// <c>ByBlock</c>; <c>ByLayer</c> where the record gives none. The name is as the record spells it, the spaces around it
        /// taken off.
        /// </summary>
        /// <value>Set, a linetype of the file's linetype table, letters of either case the same, or BYLAYER or BYBLOCK.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the linetype set is not in the file's linetype table.</exception>
        /// <exception cref="InvalidOperationException">Thrown for a vertex or an attribute that was erased on its
        /// own.</exception>
        public string Linetype
        {
            get
            {
                string linetype = Item.Linetype;
                string name = linetype == null ? string.Empty : DxfReader.NameOf(linetype);
                return name.Length == 0 ? "ByLayer" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!string.Equals(value, Linetype, StringComparison.Ordinal))
                {
                    LookChanging();
                    Item.Linetype = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets the scale of the entity's linetype (group 48), as AutoCAD's <c>LinetypeScale</c>: 2 draws its dashes
        /// twice as long; 1 where the record gives none.
        /// </summary>
        /// <value>Set, a finite number above nought.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the scale set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a scale is set on one of a file of R12, which has no scale of an entity's own: R13 (AC1012)
        /// brought it, or for a vertex or an attribute that was erased on its own.</exception>
        public double LinetypeScale
        {
            get =>
                Numbers.TryRead(Item.File.CommonValueOf(Item, 48), out double scale) && Guard.IsFinite(scale)
                    ? scale
                    : 1.0;
            set
            {
                // The scale it has changes nothing, whatever the file holds.
                if (Same(value, LinetypeScale))
                {
                    return;
                }

                Guard.Positive(value, nameof(value), "A linetype scale has to be a finite number above nought.");
                Item.File.Requires(1012, "linetype scale of an entity's own", "R13 (AC1012)");
                LookChanging();
                Item.File.SetCommon(Item, 48, Numbers.Exact(value));
            }
        }

        /// <summary>
        /// Gets or sets the lineweight of the entity (group 370), as AutoCAD's <c>LineWeight</c>:
        /// <see cref="DxfLineWeight.LineWeight025"/> is a line 0.25 mm wide; <see cref="DxfLineWeight.ByLayer"/> where the
        /// record gives none.
        /// </summary>
        /// <value>Set, one of <see cref="DxfLineWeight"/>.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the weight set is not one of AutoCAD's.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a weight is set on one of a file older than R2000 (AC1015), which has no lineweights, or for a
        /// vertex or an attribute that was erased on its own.</exception>
        public DxfLineWeight LineWeight
        {
            get => (DxfLineWeight)(Item.Lineweight ?? -1);
            set
            {
                if (value != LineWeight)
                {
                    LookChanging();
                    Item.Lineweight = (int)value;
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the entity is drawn (group 60), as AutoCAD's <c>Visible</c>: false where the record writes it
        /// invisible, 1; true where it gives none.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when its visibility is changed in a file of R12, which writes none: R13 (AC1012) brought it, or for a
        /// vertex or an attribute that was erased on its own.</exception>
        public bool Visible
        {
            get => !Item.IsHidden;
            set
            {
                if (value != Visible)
                {
                    Item.File.Requires(1012, "visibility of an entity", "R13 (AC1012)");
                    LookChanging();
                    Item.File.SetCommon(Item, 60, value ? "0" : "1");
                }
            }
        }

        /// <summary>
        /// Gets or sets how much the entity lets show through it (group 440), as AutoCAD's <c>Transparency</c>: BYLAYER where the
        /// record gives none, BYBLOCK, or an alpha from 0, clear, to 255, solid, as <see cref="DxfTransparency"/> says.
        /// </summary>
        /// <value>
        /// Set, BYLAYER takes the group out; BYBLOCK or an alpha writes it, 0x01000000 or 0x020000TT, after the colour where
        /// AutoCAD writes it. The transparency the entity has changes nothing.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the transparency set is an error value.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a transparency is set on one of a file older than R2004 (AC1018), which has none, or for a
        /// vertex or an attribute that was erased on its own.</exception>
        public DxfTransparency Transparency
        {
            get =>
                Item.MayHoldTransparency
                && int.TryParse(
                    Item.File.CommonValueOf(Item, 440)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int value
                )
                    ? DxfTransparency.OfValue(value)
                    : DxfTransparency.ByLayer;
            set
            {
                if (value == Transparency)
                {
                    return;
                }

                if (value.IsInvalid)
                {
                    throw new ArgumentException(
                        "A transparency is by layer, by block or by alpha: an error value is not written.",
                        nameof(value)
                    );
                }

                Item.File.Requires(1018, "transparency", "R2004 (AC1018)");
                LookChanging();
                Item.File.SetCommon(
                    Item,
                    440,
                    value.IsByLayer ? null : value.Value.ToString(CultureInfo.InvariantCulture)
                );
            }
        }

        /// <summary>
        /// Gets the hyperlinks of the entity, as AutoCAD's <c>Hyperlinks</c>: those of its extended data of the application
        /// PE_URL, read and written as <see cref="DxfHyperLinkCollection"/> says.
        /// </summary>
        public DxfHyperLinkCollection Hyperlinks => new DxfHyperLinkCollection(this);

        /// <summary>
        /// Gets what owns the entity, as AutoCAD's <c>OwnerId</c> names it: the block it is in,
        /// <see cref="DxfDatabase.ModelSpace"/> for an entity of model space; for a record that follows an entity, as a VERTEX
        /// of a POLYLINE or an ATTRIB of an INSERT, that entity. Null for one made in code and not yet added, or erased.
        /// </summary>
        public DxfDBObject Owner
        {
            get
            {
                if (IsErased)
                {
                    return null;
                }

                if (Item.Parent != null)
                {
                    return Of(Item.Parent);
                }

                if (!IsResident || Item.Space == null)
                {
                    return null;
                }

                // Model and paper space stand for their entities once the drawing is opened, whether walked yet or not.
                DxfDatabase database = Item.File.Database;
                DxfSpaceKind kind = Item.Space.Kind;
                return Item.Space.Record
                    ?? (
                        database == null || kind == DxfSpaceKind.Block ? null
                        : kind == DxfSpaceKind.Model ? database.ModelSpace
                        : database.PaperSpace
                    );
            }
        }

        /// <summary>
        /// Gets the name of the block the entity is in, as AutoCAD's <c>BlockName</c>: <c>*Model_Space</c> for an entity of
        /// model space and <c>*Paper_Space</c> for one of paper space, whatever the file calls them; that of the entity it
        /// follows for a VERTEX or an ATTRIB; null where <see cref="Owner"/> is null.
        /// </summary>
        public string BlockName => Owner is DxfEntity parent ? parent.BlockName : (Owner as DxfBlockTableRecord)?.Name;

        /// <summary>
        /// Gives the entity the look of another, as AutoCAD's <c>SetPropertiesFrom</c> does: its layer, colour, true colour and
        /// the name of its colour book, linetype, linetype scale, lineweight and whether it is drawn. Everything is checked
        /// before anything is written: a look this entity's file cannot hold changes nothing.
        /// </summary>
        /// <param name="entity">The entity whose look is taken.</param>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the layer's name is one AutoCAD does not take, or the linetype is not
        /// in the linetype table of this entity's file.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the look has a true colour, a lineweight, a linetype scale or an invisibility this entity's file
        /// is too old to hold, as their setters say, or this entity is a vertex or an attribute that was erased on its
        /// own.</exception>
        public void SetPropertiesFrom(DxfEntity entity)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            string layer = entity.Layer;
            int colour = entity.ColorIndex;
            int? trueColour = entity.TrueColor;
            string book = trueColour.HasValue ? entity.Item.File.CommonValueOf(entity.Item, 430) : null;
            string linetype = entity.Linetype;
            double scale = entity.LinetypeScale;
            DxfLineWeight weight = entity.LineWeight;
            bool visible = entity.Visible;
            DxfTransparency transparency = entity.Transparency;
            DxfFile file = Item.File;
            bool bookChanges = !string.Equals(book, file.CommonValueOf(Item, 430), StringComparison.Ordinal);

            if (!string.Equals(layer, Layer, StringComparison.Ordinal) && !file.TakesBarName("LAYER", layer))
            {
                DxfSymbolTable.CheckName(layer, nameof(entity));
            }

            if (!string.Equals(linetype, Linetype, StringComparison.Ordinal) && !file.LinetypeListed(linetype))
            {
                throw new ArgumentException(
                    "The linetype " + linetype + " is not in the file's linetype table.",
                    nameof(entity)
                );
            }

            if (
                !file.TakesTrueColours
                && ((trueColour.HasValue && trueColour != TrueColor) || (book != null && bookChanges))
            )
            {
                file.Requires(1018, "true colours", "R2004 (AC1018)");
            }

            if (weight != LineWeight)
            {
                file.Requires(1015, "lineweights", "R2000 (AC1015)");
            }

            if (!Same(scale, LinetypeScale))
            {
                file.Requires(1012, "linetype scale of an entity's own", "R13 (AC1012)");
            }

            if (visible != Visible)
            {
                file.Requires(1012, "visibility of an entity", "R13 (AC1012)");
            }

            Layer = layer;
            ColorIndex = colour;
            TrueColor = trueColour;

            if (bookChanges)
            {
                LookChanging();
                file.SetCommon(Item, 430, book);
            }

            Linetype = linetype;
            LinetypeScale = scale;
            LineWeight = weight;
            Visible = visible;

            if (!transparency.IsInvalid && file.Supports(1018))
            {
                Transparency = transparency;
            }
        }

        /// <summary>
        /// Gives the entity the look a drawing gives new entities, as AutoCAD's <c>SetDatabaseDefaults</c>: the layer
        /// (<c>$CLAYER</c>), colour (<c>$CECOLOR</c>, including a true colour from <see cref="DxfDatabase.CurrentColor"/> in R2004
        /// or later), linetype (<c>$CELTYPE</c>) and, in a drawing of R2000 or later,
        /// linetype scale (<c>$CELTSCALE</c>) and lineweight (<c>$CELWEIGHT</c>) of its header and, in a drawing of R2004 or
        /// later, the transparency of <see cref="DxfDatabase.Cetransparency"/>: a drawing whose CETRANSPARENCY is the alpha 100
        /// gives a line the alpha 100, and one whose CETRANSPARENCY is by layer leaves it by layer. An R2000 drawing has no
        /// transparency to give, and leaves the entity as it was.
        /// </summary>
        /// <param name="database">The drawing whose header gives the look.</param>
        /// <exception cref="ArgumentNullException">Thrown when the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the look cannot be held by the entity, as its setters say.</exception>
        /// <exception cref="InvalidOperationException">Thrown for a vertex or an attribute that was erased on its
        /// own.</exception>
        public void SetDatabaseDefaults(DxfDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            Layer = database.Clayer;
            Color =
                database.File.Supports(1018) && (!IsResident || Item.File.Supports(1018))
                    ? database.CurrentColor
                    : database.Cecolor;
            Linetype = database.Celtype;

            if (!database.File.Supports(1015))
            {
                return;
            }

            IReadOnlyList<DxfTypedValue> scale = database.GetHeader("$CELTSCALE");

            if (
                scale != null
                && scale.Count > 0
                && Numbers.TryRead(scale[0].Value, out double factor)
                && factor > 0.0
                && Guard.IsFinite(factor)
            )
            {
                LinetypeScale = factor;
            }

            LineWeight = database.Celweight;

            if (database.File.Supports(1018))
            {
                DxfTransparency transparency = database.Cetransparency;

                if (!transparency.IsInvalid)
                {
                    Transparency = transparency;
                }
            }
        }

        /// <summary>
        /// Gives the entity the look of the drawing it is in, as AutoCAD's <c>SetDatabaseDefaults()</c> gives one that of its
        /// database, as <see cref="SetDatabaseDefaults(DxfDatabase)"/> says. AutoCAD gives an entity in no database the look
        /// of the drawing open in its window; an entity made in code is in no drawing until it is appended, so it is refused.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the look cannot be held by the entity, as its setters say.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the entity is in no drawing, or for a vertex or an attribute that was erased on its own.</exception>
        public void SetDatabaseDefaults()
        {
            DxfDatabase database = IsResident ? Item.File.Database : null;

            if (database == null)
            {
                throw new InvalidOperationException(
                    "The "
                        + Item.Type
                        + " is in no drawing to take the look of: append it to a block first, or give the drawing."
                );
            }

            SetDatabaseDefaults(database);
        }

        #endregion

        #region The geometry

        /// <summary>
        /// Gets the box the entity's shapes fill, as AutoCAD's <c>GeometricExtents</c>: the least and greatest x, y and z the
        /// shapes of <see cref="GetGeometry"/> reach as <see cref="DxfWriter"/> writes them, its thickness not counted. An
        /// INSERT's are those of what it places; one whose block would place more than
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/> by its default, 2 000 000 entities, places nothing, as the reader leaves
        /// it, and so has no extents, as an INSERT of a block the drawing does not define has none. A class of a type the reader
        /// gives no shapes for gives its own, as a HATCH the box of its loops.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity has no shape the library reads, as AutoCAD throws
        /// for an entity with no extents: a LINE of no length, an INSERT that places nothing, a body whose data is not read.</exception>
        public virtual GeoAabb3 GeometricExtents
        {
            get
            {
                double[] box = null;

                foreach (object shape in GetGeometry())
                {
                    if (!DxfWriter.CanWrite(shape))
                    {
                        continue;
                    }

                    double[] extents = DxfWriter.ExtentsOf(shape);

                    if (extents == null)
                    {
                        continue;
                    }

                    if (box == null)
                    {
                        box = (double[])extents.Clone();
                        continue;
                    }

                    for (int i = 0; i < 3; i++)
                    {
                        box[i] = Math.Min(box[i], extents[i]);
                        box[i + 3] = Math.Max(box[i + 3], extents[i + 3]);
                    }
                }

                if (box == null)
                {
                    throw new InvalidOperationException(
                        "The " + Item.Type + " has no shape the library reads to give it extents."
                    );
                }

                return new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
            }
        }

        /// <summary>
        /// Gets the library's shapes for the entity, as <see cref="DxfReader"/> reads it with its default options: a
        /// <see cref="GeoLine3"/> for a LINE, two <see cref="GeoTriangle3"/> for a 3DFACE whose corners are not in one plane,
        /// the shapes of its block placed for an INSERT; none for a type the reader does not read, as a HATCH, or an entity with
        /// no shape to it, as a LINE of no length. A LEADER gives its curve, as the reader reads it and AutoCAD intersects a
        /// leader on it: a <see cref="GeoPolyline3"/> through its vertices, a vertex on the one before it left out, so that the
        /// leader from (0, 0, 0) to (10, 5, 0) meets the line x = 5 at (5, 2.5, 0); splined, the <see cref="GeoSpline3"/> of the
        /// spline <see cref="DxfLeader.Explode"/> fits through them; none where fewer than two of its vertices are apart. A
        /// MULTILEADER gives the lines of its leaders, as <see cref="DxfMLeader"/> says, and not its words or block. An IMAGE and a
        /// WIPEOUT, which the reader does not read, give the closed <see cref="GeoPolyline3"/> of their
        /// <see cref="DxfRasterImage.GetVertices"/>, the frame of the image or its boundary where it is clipped; an OLE2FRAME the
        /// closed <see cref="GeoPolyline3"/> of the four corners of its <see cref="DxfOle2Frame.Position3d"/>.
        /// </summary>
        /// <returns>The shapes, in the coordinates of the file, the same list until the entity is changed; of an IMAGE, a
        /// WIPEOUT and an OLE2FRAME, a new list on each call.</returns>
        public IReadOnlyList<object> GetGeometry()
        {
            if (Item.Type != "INSERT")
            {
                return OwnGeometry() ?? Item.Shapes;
            }

            if (Item.Shape is DxfInsert insert)
            {
                var placed = new List<object>();

                foreach (DxfShape shape in insert.GetPlacedEntities())
                {
                    placed.Add(shape.Shape);
                }

                return placed.AsReadOnly();
            }

            return NoShapes;
        }

        /// <summary>
        /// The shapes <see cref="GetGeometry"/> gives, for a drawing to walk: where the entity has one shape that no list holds
        /// yet, the shape in <paramref name="one"/> and no list, which the million entities of a drawing each had made for them
        /// to be walked once; the list, and <paramref name="one"/> null, otherwise.
        /// </summary>
        internal IReadOnlyList<object> GeometryOrOne(out object one)
        {
            one = null;

            if (Item.Type == "INSERT")
            {
                return GetGeometry();
            }

            return OwnGeometry() ?? Item.ShapesOrOne(out one);
        }

        /// <summary>
        /// The shapes of a class whose type <see cref="DxfReader"/> reads none of, given by <see cref="GetGeometry"/> in their
        /// place, as an IMAGE its boundary; null, the reader's, unless the class says otherwise.
        /// </summary>
        private protected virtual IReadOnlyList<object> OwnGeometry() => null;

        /// <summary>
        /// The one shape of the kind a typed conversion gives: of space at the default tolerance, that of
        /// <see cref="GetGeometry"/> where it is of the kind, else the record read as the reader reads it at the tolerance given,
        /// with the polyline's kind asked for (<paramref name="loop"/>, <paramref name="arcs"/>); of the plane, the record read
        /// with <see cref="DxfReadOptions.PlanAs2D"/>. Refused, with the reason, where the entity is erased, the reader reads no
        /// shape of it or more than one, the shape is of space where one of the plane is asked for, or of another kind, which
        /// <paramref name="kind"/> words where it is given (given the list of shapes where there are more than one).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown where the entity gives no shape of the kind.</exception>
        private protected T ShapeAs<T>(
            string method,
            bool plan,
            Tolerance tolerance,
            bool? loop = null,
            bool arcs = false,
            Func<object, string> kind = null
        )
        {
            if (IsErased)
            {
                throw new InvalidOperationException(TypeAndHandle + " is erased, and gives no shape.");
            }

            if (!plan && tolerance.Equals(Tolerance.Default))
            {
                IReadOnlyList<object> shapes = GetGeometry();

                if (shapes.Count == 1 && shapes[0] is T kept)
                {
                    return kept;
                }
            }

            List<object> read = Item.File.ShapesOf(Item, tolerance, plan, loop, arcs, out string why);

            if (read.Count == 0)
            {
                throw new InvalidOperationException(
                    TypeAndHandle
                        + " has no shape for "
                        + method
                        + " to give: the reader reads none of a "
                        + Item.Type
                        + " "
                        + (why ?? "of this record")
                        + "."
                );
            }

            if (read.Count == 1 && read[0] is T shape)
            {
                return shape;
            }

            if (read.Count > 1)
            {
                throw new InvalidOperationException(
                    kind?.Invoke(read)
                        ?? TypeAndHandle
                            + " is read as "
                            + read.Count.ToString(CultureInfo.InvariantCulture)
                            + " shapes, not one "
                            + typeof(T).Name
                            + ": GetGeometry gives them."
                );
            }

            if (plan && InSpace(read[0]))
            {
                throw new InvalidOperationException(
                    TypeAndHandle
                        + " does not lie on the floor, the XY plane at a height within the point tolerance of nought, as "
                        + method
                        + " asks: "
                        + method.Substring(0, method.Length - 1)
                        + "3 gives it in space."
                );
            }

            throw new InvalidOperationException(
                kind?.Invoke(read[0])
                    ?? TypeAndHandle + " is read as a " + read[0].GetType().Name + ", not a " + typeof(T).Name + "."
            );
        }

        /// <summary>The entity as a message names it: its type and its handle, "The LINE 1A".</summary>
        private protected string TypeAndHandle => "The " + Item.Type + (Handle == null ? string.Empty : " " + Handle);

        /// <summary>Whether a shape the reader gives is one of space.</summary>
        private static bool InSpace(object shape) =>
            shape is GeoPoint3
            || shape is GeoLine3
            || shape is GeoRay3
            || shape is GeoXLine3
            || shape is GeoCircle3
            || shape is GeoArc3
            || shape is GeoEllipse3
            || shape is GeoSpline3
            || shape is GeoPolyline3
            || shape is GeoPolygon3
            || shape is GeoPolylineArc3
            || shape is GeoPolygonArc3;

        /// <summary>
        /// Moves, turns, scales or mirrors the entity by a transformation, as AutoCAD's <c>TransformBy</c> does: its record is
        /// written anew with the new geometry, its look kept, and its extended data moved with it in the same writing, as
        /// <see cref="DxfDBObject.XDataTransformBy"/> moves it: a world position (1011) moved, a displacement (1012) and a
        /// direction (1013) turned, a distance (1041) and a scale factor (1042) scaled, and made negative by a mirror. An entity
        /// with none of those keeps its extended data's bytes. Each class moves its own geometry as its page says.
        /// <para>
        /// The values the 2D constraints of model or paper space hold of an entity moved, turned, mirrored or scaled alike in
        /// their plane move with it, as AutoCAD 2021 writes them. The library solves no constraint: an object moved without
        /// the others it is tied to leaves the constraints unmet, which AutoCAD drops when it opens such a DXF and keeps of
        /// a DWG. A Fix goes with its entity, so that it stays met; AutoCAD 2021 keeps the point a Fix holds where it was,
        /// even when all the objects are moved through its API.
        /// </para>
        /// <para>
        /// An entity taken out of the plane of its constraints, a line moved 5 in z or a circle tilted, loses them when the
        /// drawing is saved, as at AutoCAD 2021's MOVE: with them a dimensional constraint's dimension, and what no constraint
        /// is left on. Moving it back before the save does not bring them back. A line tilted about itself stays in the plane.
        /// </para>
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown where the class refuses the transformation, as an INSERT one that would
        /// shear it; nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a table is erased, or a vertex or an attribute that was erased on its own.</exception>
        /// <exception cref="NotSupportedException">Thrown for an entity whose type the library keeps as it is, a
        /// <see cref="DxfUnknownEntity"/> (an MLINE, a REGION, a 3DSOLID, a BODY, a SURFACE, a PLANESURFACE and a NURBSURFACE
        /// are moved by a transformation that scales alike).</exception>
        public void TransformBy(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            DxfItem item = Item;
            DxfFile file = item.File;
            List<DxfItem.PendingData> pending = null;
            int count = item.Parent == null ? file.RecordCount(item) : 1;

            // A record that follows an entity moved with it has its data moved by that entity, once.
            if (item.Parent == null || !item.Parent.CarryingFollowers)
            {
                foreach (int r in file.WorldDataRecords(item))
                {
                    List<DxfTypedValue> data = TransformedData(file.XDataOf(item, r), transform);

                    if (data != null)
                    {
                        pending = pending ?? new List<DxfItem.PendingData>();
                        pending.Add(new DxfItem.PendingData(r, file.RecordType(item, r), data));
                    }
                }
            }

            item.PendingRecords = pending;
            item.CarryingFollowers = item.Parent == null && count > 1;
            List<DxfItem.PendingData> left;

            try
            {
                TransformEntity(transform);
            }
            finally
            {
                left = item.PendingRecords;
                item.PendingRecords = null;
                item.CarryingFollowers = false;
            }

            file.TransformConstraintNodes(item, transform);

            // Where the class wrote nothing of a record, its extended data is written alone.
            foreach (DxfItem.PendingData data in left ?? new List<DxfItem.PendingData>())
            {
                if (data.Index == 0)
                {
                    WriteXData(data.Groups, false);
                }
                else
                {
                    FollowerAt(data.Index).WriteXData(data.Groups, false);
                }
            }
        }

        /// <summary>
        /// Moves the entity's geometry by a transformation, as the class's page says, in one writing of its records where it
        /// can: <see cref="TransformBy"/> gives the extended data moved to that writing.
        /// </summary>
        /// <param name="transform">The transformation, not null.</param>
        private protected abstract void TransformEntity(GeoTransform3 transform);

        /// <summary>
        /// Gets a copy of the entity moved by a transformation, as AutoCAD's <c>GetTransformedCopy</c> does: an entity of the
        /// same class and look in no file, to be added to one by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <returns>The copy, with no handle, owner, reactors or extension dictionary; its extended data kept, and the contexts
        /// of an annotative one, as <see cref="Clone"/> says. The copy of an annotative TEXT, ATTDEF or ATTRIB of contexts has
        /// the context it is shown at moved alone, and its record where that context is the default, but for its height, width
        /// factor and lean, which its record holds for every context, as AutoCAD 2021's <c>GetTransformedCopy</c> moves it:
        /// moved by (10, 5), the TEXT shown at (11, 12) at 1:1 beside a default of 1:2 at (40, 12) is shown at (21, 17), its
        /// context of 1:2 left at (40, 12) (check D35c); its <see cref="TransformBy"/> moves every context, and so does this of an
        /// MTEXT or an INSERT. The identity, to the bit, gives the entity's <see cref="Clone"/>, of any class.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased, as AutoCAD refuses an erased object.</exception>
        /// <exception cref="NotSupportedException">Thrown for a <see cref="DxfUnknownEntity"/> given another transformation than
        /// the identity, where <see cref="TransformBy"/> refuses it.</exception>
        public DxfEntity GetTransformedCopy(GeoTransform3 transform) => TransformedCopy(transform, true);

        /// <summary>
        /// A copy of the entity moved by a transformation, as <see cref="GetTransformedCopy"/> gives one where
        /// <paramref name="shownAlone"/> is true; where it is false, every context of an annotative text moved with it, as its
        /// <see cref="TransformBy"/> moves them, for the copies the library places itself: an INSERT's parts, a drawing inserted.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        internal DxfEntity TransformedCopy(
            GeoTransform3 transform,
            bool shownAlone,
            bool? intoSpace = null,
            bool explodes = false
        )
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            RefuseCopyOfErased();
            DxfEntity copy = Copy();

            // Where the caller knows the kind of owner the copy goes into, an attribute definition is placed for it first.
            DxfAttributeDefinition placed =
                intoSpace is bool space
                && copy is DxfAttributeDefinition definition
                && definition.PlaceBeforeMoving(space)
                    ? definition
                    : null;

            if (!DxfOcsTransform.IsIdentity(transform))
            {
                if (explodes && copy is DxfDBText text)
                {
                    // EXPLODE of an INSERT not scaled alike, or mirrored, places a text its own way.
                    text.ExplodeBy(transform);
                }
                else if (explodes && copy is DxfBlockReference reference)
                {
                    // An INSERT out of one is written as EXPLODE writes it, its ATTRIBs readable unless MIRRTEXT is 1, when
                    // AutoCAD 2021 leaves them mirrored.
                    reference.ExplodeBy(transform, Item.File.Database?.Mirrtext != true);
                }
                else if (shownAlone)
                {
                    copy.MoveCopy(transform);
                }
                else
                {
                    copy.TransformBy(transform);
                }
            }

            // One held by its middle is placed again where it then stands: AutoCAD 2021 explodes such a one (72 of 4) through a
            // mirror with its first point about the second mirrored, not where the mirror takes the first.
            if (placed?.HorizontalMode == DxfTextHorizontalMode.TextMid)
            {
                placed.Realign(true);
            }

            return copy;
        }

        /// <summary>Moves a copy just made by a transformation, as <see cref="GetTransformedCopy"/> moves it: by <see cref="TransformBy"/> unless the class says otherwise.</summary>
        private protected virtual void MoveCopy(GeoTransform3 transform) => TransformBy(transform);

        /// <summary>
        /// Gets a copy of the entity as it is, as AutoCAD's <c>Clone</c> gives one of an object: an entity of the same class
        /// and look in no file, a <see cref="DxfUnknownEntity"/> among them, its records as the file has them but its handle,
        /// owner, space, reactors and extension dictionary; a VERTEX the vertex class it is, an ATTRIB an attribute. It is added
        /// to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>, as a copy from another drawing is: see
        /// that method for the pointers it carries.
        /// </summary>
        /// <remarks>
        /// A copy of an annotative TEXT, attribute, MTEXT or INSERT carries the contexts of its original, as AutoCAD 2021's
        /// <c>Clone</c> keeps them, and of each ATTRIB of an INSERT: in no file it is shown at the scales its original is
        /// (<see cref="DxfDBObject.HasContext"/>), reads where its original is read, and is moved with every context; added to
        /// its original's drawing, it is given an extension dictionary of those contexts, as AutoCAD writes its copy's (check
        /// D35c). Added to another drawing, it keeps them on that drawing's scales of their names, a scale it lacks added, as
        /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> says (check D35d); to a drawing that holds no list of
        /// scales, older than R2007, it leaves them behind, given the placing it is read at, its ATTRIBs read at their records.
        /// </remarks>
        /// <returns>The copy.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        public DxfEntity Clone()
        {
            RefuseCopyOfErased();
            return Copy();
        }

        /// <summary>
        /// Gets the entities the entity breaks into, as AutoCAD's <c>Explode</c>: new entities in no file. A
        /// <see cref="DxfBlockReference"/> gives the entities of its block placed where it puts them, a MINSERT those of every cell;
        /// a polyline its lines and arcs; a polyface and a polygon mesh a 3DFACE for each face; an MTEXT a TEXT for each line; a
        /// dimension and a table the entities of the block they are drawn with, placed; a LEADER its lines, or its spline, and its
        /// arrowhead; a MULTILEADER its words or block, its leader lines and arrows; an MLINE its lines and caps; a HELIX its
        /// spline; a HATCH of a
        /// pattern the dashes of its pattern cut by its loops. Any other entity refuses, as AutoCAD answers <c>eNotApplicable</c>
        /// for one that does not break, a LINE or a CIRCLE; and so do a HATCH filled solid or with a gradient, a MESH, and a
        /// BODY and a surface, which AutoCAD breaks with its solid modeler, each saying why.
        /// </summary>
        /// <returns>The entities, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="NotSupportedException">Thrown for a class that does not break into others.</exception>
        public virtual IReadOnlyList<DxfEntity> Explode() =>
            throw new NotSupportedException(
                "A " + GetType().Name + " does not break into other entities: AutoCAD answers eNotApplicable."
            );

        /// <summary>
        /// Joins another curve into the entity, as AutoCAD's <c>JoinEntity</c> does by the rules of its JOIN: the entity's record
        /// is written anew to run over both, its look and every group the joining is not about kept, and the other is left as it
        /// is, for the caller to erase. Ends meet within the point tolerance of <see cref="Tolerance.Default"/>, 0.001, measured
        /// in space.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What joins into what, as AutoCAD's JOIN says. A <see cref="DxfLine"/> takes lines along its line, overlapping or with
        /// gaps between them, and runs from the lowest of all their ends to the highest in its own direction: the line from
        /// (0, 0, 0) to (10, 0, 0) joined to the one from (25, 0, 0) to (15, 0, 0) runs to (25, 0, 0). A <see cref="DxfArc"/>
        /// takes arcs of its circle, gaps and all, counter-clockwise from its start: the quarter from 0 to pi / 2 joined to the
        /// arc from pi to 3 pi / 2 runs from 0 to 3 pi / 2, and to one that reaches back over its start, from that one's start; a
        /// <see cref="DxfEllipse"/> takes elliptical arcs of its ellipse alike, by its parameter. An arc whose normal is the other
        /// way is the same arc run the other way. One that would make the whole circle or ellipse is refused, as AutoCAD's JOIN
        /// makes a CIRCLE of it, which an ARC is not. Where either end moves both are written, the start within a turn: an
        /// ellipse whose file gives the parameters -3 and -2 joined to its arc from 2 pi - 2 to 2 pi - 1.5 runs from 2 pi - 3
        /// to 2 pi - 1.5. The gaps follow the JOIN command; that AutoCAD's <c>JoinEntity</c> fills them too is not confirmed.
        /// </para>
        /// <para>
        /// A <see cref="DxfPolyline"/> or a <see cref="DxfPolyline2d"/> takes lines, arcs and polylines of the plane of its normal
        /// at its elevation, the whole of each arc within the tolerance of that plane, end to end at either of its ends, each
        /// turned to run on along it: an arc as a segment of its bulge,
        /// turned over where its normal is the other way, a polyline with its bulges and widths, a line or an arc of no width;
        /// the polyline (0, 0), (10, 0) joined to the arc of radius 5 about (10, 5) from -pi / 2 to pi / 2 is (0, 0), (10, 0),
        /// (10, 10) with a bulge of 1 on its second vertex. A <see cref="DxfPolyline3d"/> takes lines, 3D polylines and polylines
        /// of the plane with no arc, in any plane; a curved one is refused, as AutoCAD's JOIN makes a spline of a 3D polyline
        /// joined to a curve, which a POLYLINE does not become in place. A <see cref="DxfSpline"/> takes lines, arcs, elliptical
        /// arcs, helixes, polylines and splines, each as the spline that is exactly it (<see cref="DxfCurve.Spline"/>, a polyline fitted
        /// with a spline as the one of the vertices it is drawn through), all raised to the
        /// highest degree among them and joined with their knots run on one from the other, the spline's own kept (an arc run on
        /// by its angle, a polyline by 1 a segment and a line by 1, as AutoCAD 2021 ran them on a spline of knots 0 to 56.57); it is
        /// given by its control points from then on.
        /// Where the joined ends come back together the polyline or spline is closed, its last vertex the first: the polyline of
        /// one side of a square 10 by 10 joined to lines of the other three is closed, of area 100.
        /// </para>
        /// <para>
        /// A closed curve is not joined, nor is a fitted polyline or a polyline of no vertices, and a piece of no length at an end
        /// is joined and adds nothing. A piece that would run back over the one at the end it meets, to that one's far end
        /// through its middle, is not joined, as a line drawn twice is not: the line from (10, 0) back to (0, 0) is not joined to
        /// the polyline (0, 0), (10, 0), which it would close into a loop of no area. A spline's flags that it is planar and
        /// linear (8 and 16 of group 70) are taken off where it no longer is.
        /// The vertices of a POLYLINE are written anew, each with a handle of its own, the POLYLINE and its SEQEND keeping theirs;
        /// a LWPOLYLINE keeps the groups of its own vertices.
        /// </para>
        /// </remarks>
        /// <param name="secondaryEntity">The curve to join, in this entity's drawing, another or none.</param>
        /// <exception cref="ArgumentNullException">Thrown when the curve is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the curve is this entity or erased, or is not joined: of a kind this
        /// one does not take, closed, out of its plane, not along its line or of its circle, meeting neither end within the
        /// tolerance, running back over the piece at that end, having no vertices, or making an arc whole. Nothing is written
        /// then.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the entity has no ends to join at: a closed polyline or spline, a whole ellipse, a fitted
        /// polyline, a line of no length, a polyline of no vertices, or for a vertex or an attribute that was erased on
        /// its own.</exception>
        /// <exception cref="NotSupportedException">Thrown for a class AutoCAD's JOIN joins nothing into, as a CIRCLE or a TEXT.</exception>
        public void JoinEntity(DxfEntity secondaryEntity)
        {
            if (secondaryEntity == null)
            {
                throw new ArgumentNullException(nameof(secondaryEntity));
            }

            DxfJoin.Join(this, new[] { secondaryEntity }, true);
        }

        /// <summary>
        /// Joins other curves into the entity, as AutoCAD's <c>JoinEntities</c> does, by the rules <see cref="JoinEntity"/> says:
        /// those that join, in one writing of the entity, and the others left out, each left as it is for the caller to erase.
        /// Pieces joined end to end are chained on from the entity's end, then back from its start, each time the one of lowest
        /// index of those that meet the end reached, so that the lines of a square given in any order close a polyline of one of
        /// them; 10 000 lines in any order are chained in time along their count. Lines join whatever their order. Arcs and
        /// elliptical arcs are taken in the order of their starts counter-clockwise from the entity's end, the lower index first
        /// at one angle, each run on from the entity as it stands then, so that their order does not change what they make: the
        /// circular quarter from 0 to pi / 2 given the arcs from 3 pi / 2 to 7 pi / 4 and from 7 pi / 4 round to pi / 8, in either
        /// order, runs to 7 pi / 4 and leaves out the second, which would make it a whole circle, while co-elliptic arcs covering
        /// a full turn close the ellipse into a whole ELLIPSE.
        /// </summary>
        /// <param name="otherEntities">The curves to join; one given twice is joined once.</param>
        /// <returns>The indices of the curves joined, in increasing order; none where none joins, and nothing is written then.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the list is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a curve is null, erased or this entity.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the entity has no ends to join at, as <see cref="JoinEntity"/> says, or for a vertex or an
        /// attribute that was erased on its own.</exception>
        /// <exception cref="NotSupportedException">Thrown for a class AutoCAD's JOIN joins nothing into, as a CIRCLE or a TEXT.</exception>
        public IReadOnlyList<int> JoinEntities(IReadOnlyList<DxfEntity> otherEntities)
        {
            if (otherEntities == null)
            {
                throw new ArgumentNullException(nameof(otherEntities));
            }

            return DxfJoin.Join(this, otherEntities, false).AsReadOnly();
        }

        /// <summary>
        /// Gets the system of the entity's own coordinates, as AutoCAD's <c>Ecs</c>: the one the arbitrary axis algorithm of the
        /// DXF reference makes of its extrusion (group 210), taking a point of it to the world; the world's own where the
        /// extrusion is (0, 0, 1) or the record gives none.
        /// </summary>
        public GeoTransform3 Ecs
        {
            get
            {
                GeoVector3 normal = GetNormal();
                OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
                return new GeoTransform3(
                    new double[,]
                    {
                        { u.X, v.X, normal.X, 0.0 },
                        { u.Y, v.Y, normal.Y, 0.0 },
                        { u.Z, v.Z, normal.Z, 0.0 },
                        { 0.0, 0.0, 0.0, 1.0 },
                    }
                );
            }
        }

        #endregion

        #region Planes and crossings

        private static readonly Dictionary<Tuple<Type, Type>, MethodInfo> Crossings =
            new Dictionary<Tuple<Type, Type>, MethodInfo>();

        /// <summary>
        /// Gets whether the entity lies in one plane, as AutoCAD's <c>IsPlanar</c>: whether <see cref="GetPlane"/> finds one, to
        /// <see cref="Tolerance.Default"/>. A line, and a polyline whose vertices run along one line, lie in one; a 3D polyline
        /// with a corner 0.002 off the plane of the others does not. A <see cref="DxfSpline"/> gives what its record says, the
        /// flag 8 of its group 70.
        /// </summary>
        public virtual bool IsPlanar => TryGetPlane(out _);

        /// <summary>
        /// Gets the plane the entity lies in, as AutoCAD's <c>GetPlane</c>: that of its extrusion through its first point where
        /// all of it lies in that, as a circle, an arc, a polyline or a text does; else the plane its shapes span, as a 3DFACE's
        /// or a SPLINE's. An entity along one line, as a LINE, lies in the plane through it whose normal is nearest its
        /// extrusion, the extrusion itself where the line runs across it; a point, in the plane of its extrusion. Points and planes are compared to
        /// <see cref="Tolerance.Default"/>. A class of a type the reader gives no shapes for gives its own, as a HATCH the plane of
        /// its extrusion.
        /// </summary>
        /// <returns>The plane, its origin the entity's first point.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the entity does not lie in one plane, as AutoCAD answers
        /// eNotPlanar, or has no shape the library reads.</exception>
        public virtual GeoPlane3 GetPlane()
        {
            if (!TryGetPlane(out GeoPlane3 plane))
            {
                throw new InvalidOperationException(
                    "The "
                        + Item.Type
                        + " "
                        + (Handle ?? string.Empty)
                        + " does not lie in one plane, or has no shape the library reads, as AutoCAD answers eNotPlanar."
                );
            }

            return plane;
        }

        /// <summary>
        /// Gets the points where the entity and another meet, as AutoCAD's <c>IntersectWith</c>: worked out by the library's
        /// shapes for both (<see cref="GetGeometry"/>), each pair of a shape of this entity and one of the other, to
        /// <see cref="Tolerance.Default"/>. As AutoCAD's, it meets curves and edges, not areas: a closed polyline, a SOLID, a
        /// 3DFACE and a mesh by the segments and arcs of their edges, so that the square of side 4 about the origin meets the line
        /// from (-10, 0, 0) to (10, 0, 0) at (-2, 0, 0) and (2, 0, 0), and the line through its middle up the z axis nowhere. A
        /// chain the library has no intersection of with a shape is taken segment by segment and arc by arc, and a POINT meets
        /// a shape where it lies on it. An entity that is to run on past its ends, as the type of intersection says, is taken as
        /// <see cref="DxfIntersect"/> says: the line from (-5, -5, 0) to (-5, 5, 0) meets the polyline (0, 0), (10, 0), (10, 10),
        /// extended, at (-5, 0, 0).
        /// </summary>
        /// <param name="entityPointer">The other entity.</param>
        /// <param name="intersectType">Which entity runs on past its ends.</param>
        /// <returns>
        /// The points, each once, in the order they are found: the line from (0, 0, 0) to (10, 0, 0) meets the circle of radius 3
        /// about (10, 0, 0) at (7, 0, 0), and extended (<see cref="DxfIntersect.ExtendThis"/>) at (13, 0, 0) too.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the type is not one of <see cref="DxfIntersect"/>.</exception>
        /// <exception cref="NotSupportedException">Thrown for a pair of shapes the library has no intersection of, as a text and
        /// a line, rather than giving none.</exception>
        public IReadOnlyList<GeoPoint3> IntersectWith(DxfEntity entityPointer, DxfIntersect intersectType)
        {
            if (entityPointer == null)
            {
                throw new ArgumentNullException(nameof(entityPointer));
            }

            if (intersectType < DxfIntersect.OnBothOperands || intersectType > DxfIntersect.ExtendBoth)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(intersectType),
                    intersectType,
                    "The type of intersection is one of DxfIntersect."
                );
            }

            bool extendThis = intersectType == DxfIntersect.ExtendThis || intersectType == DxfIntersect.ExtendBoth;
            bool extendOther = intersectType == DxfIntersect.ExtendArgument || intersectType == DxfIntersect.ExtendBoth;
            Tolerance tolerance = Tolerance.Default;
            var points = new List<GeoPoint3>();

            List<object> ours = Shapes(this, extendThis);
            List<object> others = Shapes(entityPointer, extendOther);

            foreach (object mine in ours)
            {
                foreach (object theirs in others)
                {
                    foreach (GeoPoint3 point in Meeting(mine, theirs, tolerance))
                    {
                        AddOnce(points, point, tolerance);
                    }
                }
            }

            return points.AsReadOnly();
        }

        /// <summary>
        /// Gets the points where the boxes of the entity and another meet, as AutoCAD's <c>BoundingBoxIntersectWith</c>: where
        /// an edge of the one box of <see cref="GeometricExtents"/> enters or leaves the other box, each way, to
        /// <see cref="Tolerance.Default"/>. Two flat boxes in one plane meet where their outlines cross: the box of the line from
        /// (0, 0, 0) to (10, 10, 0) and that of the line from (5, 5, 0) to (15, 15, 0) meet at (10, 5, 0) and (5, 10, 0). A box
        /// is never extended, whatever the type of intersection.
        /// </summary>
        /// <param name="entityPointer">The other entity.</param>
        /// <param name="intersectType">The type of intersection, as AutoCAD takes it; a box does not run on.</param>
        /// <returns>The points, each once, in the order they are found.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the type is not one of <see cref="DxfIntersect"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when either entity has no extents, as <see cref="GeometricExtents"/> says.</exception>
        public IReadOnlyList<GeoPoint3> BoundingBoxIntersectWith(DxfEntity entityPointer, DxfIntersect intersectType)
        {
            if (entityPointer == null)
            {
                throw new ArgumentNullException(nameof(entityPointer));
            }

            if (intersectType < DxfIntersect.OnBothOperands || intersectType > DxfIntersect.ExtendBoth)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(intersectType),
                    intersectType,
                    "The type of intersection is one of DxfIntersect."
                );
            }

            GeoAabb3 mine = GeometricExtents;
            GeoAabb3 theirs = entityPointer.GeometricExtents;
            Tolerance tolerance = Tolerance.Default;
            var points = new List<GeoPoint3>();

            foreach (
                KeyValuePair<GeoAabb3, GeoAabb3> pair in new[]
                {
                    new KeyValuePair<GeoAabb3, GeoAabb3>(mine, theirs),
                    new KeyValuePair<GeoAabb3, GeoAabb3>(theirs, mine),
                }
            )
            {
                foreach (GeoLine3 edge in Edges(pair.Key, tolerance))
                {
                    foreach (GeoPoint3 point in pair.Value.GetIntersections(edge, tolerance))
                    {
                        AddOnce(points, point, tolerance);
                    }
                }
            }

            return points.AsReadOnly();
        }

        /// <summary>The plane of the entity, as <see cref="GetPlane"/> finds it; false where it lies in none.</summary>
        private bool TryGetPlane(out GeoPlane3 plane)
        {
            plane = default;
            Tolerance tolerance = Tolerance.Default;
            var points = new List<GeoPoint3>();
            var normals = new List<GeoVector3>();

            foreach (object shape in GetGeometry())
            {
                if (!Collect(shape, points, normals, tolerance))
                {
                    return false;
                }
            }

            if (points.Count == 0)
            {
                return false;
            }

            GeoPoint3 first = points[0];
            GeoVector3 own = GetNormal();

            // The extrusion first, as AutoCAD gives a circle's or a polyline's plane, then the plane a shape has of its own.
            var tried = new List<GeoVector3> { own };
            tried.AddRange(normals);

            foreach (GeoVector3 normal in tried)
            {
                if (Holds(new GeoPlane3(first, normal), points, normals, tolerance))
                {
                    plane = new GeoPlane3(first, normal);
                    return true;
                }
            }

            GeoPoint3 far = first;
            double farthest = 0.0;

            foreach (GeoPoint3 point in points)
            {
                double distance = first.DistanceTo(point);

                if (distance > farthest)
                {
                    farthest = distance;
                    far = point;
                }
            }

            if (farthest <= tolerance.EqualPoint)
            {
                plane = new GeoPlane3(first, own);
                return true;
            }

            GeoVector3 along = first.GetVectorTo(far).Divide(farthest);
            GeoPoint3 wide = first;
            double widest = 0.0;

            foreach (GeoPoint3 point in points)
            {
                double distance = first.GetVectorTo(point).CrossProduct(along).Length;

                if (distance > widest)
                {
                    widest = distance;
                    wide = point;
                }
            }

            if (widest <= tolerance.EqualPoint)
            {
                // Along one line: the plane through it whose normal is nearest the extrusion.
                GeoVector3 across = own.Subtract(along.Multiply(own.DotProduct(along)));

                if (!across.TryGetNormal(out GeoVector3 normal, tolerance))
                {
                    OcsAxes(along, out GeoVector3 u, out _);
                    normal = u;
                }

                plane = new GeoPlane3(first, normal);
                return true;
            }

            GeoVector3 spanned = first.GetVectorTo(far).CrossProduct(first.GetVectorTo(wide));

            if (
                !spanned.TryGetNormal(out GeoVector3 unit, tolerance)
                || !Holds(new GeoPlane3(first, unit), points, normals, tolerance)
            )
            {
                return false;
            }

            plane = new GeoPlane3(first, unit);
            return true;
        }

        /// <summary>Whether a plane holds every point and is the plane of every shape that has one of its own.</summary>
        private static bool Holds(
            GeoPlane3 plane,
            List<GeoPoint3> points,
            List<GeoVector3> normals,
            Tolerance tolerance
        ) => plane.ContainsAll(points, tolerance) && normals.TrueForAll(n => n.IsParallelTo(plane.Normal, tolerance));

        /// <summary>
        /// The points of a shape that fix where it lies, and the normal of its own plane where it has one: a circle's centre and
        /// normal, a polyline's vertices; false for a shape of which the library knows no plane, as a body.
        /// </summary>
        private static bool Collect(object shape, List<GeoPoint3> points, List<GeoVector3> normals, Tolerance tolerance)
        {
            switch (shape)
            {
                case GeoPoint3 s:
                    points.Add(s);
                    return true;
                case GeoLine3 s:
                    points.Add(s.StartPoint);
                    points.Add(s.EndPoint);
                    return true;
                case GeoRay3 s:
                    points.Add(s.Origin);
                    points.Add(s.Origin.Add(s.Direction));
                    return true;
                case GeoXLine3 s:
                    points.Add(s.Origin);
                    points.Add(s.Origin.Add(s.Direction));
                    return true;
                case GeoCircle3 s:
                    points.Add(s.Center);
                    normals.Add(s.Normal);
                    return true;
                case GeoArc3 s:
                    points.Add(s.Center);
                    points.Add(s.StartPoint);
                    normals.Add(s.Normal);
                    return true;
                case GeoEllipse3 s:
                    points.Add(s.Center);
                    normals.Add(s.Normal);
                    return true;
                case GeoTriangle3 s:
                    points.Add(s.A);
                    points.Add(s.B);
                    points.Add(s.C);
                    return true;
                case GeoPolygon3 s:
                    points.AddRange(s.Vertices);
                    normals.Add(s.Normal);
                    return true;
                case GeoPolygonArc3 s:
                    points.AddRange(s.Vertices);
                    normals.Add(s.Normal);
                    return true;
                case GeoPolyline3 s:
                    points.AddRange(s.Vertices);
                    return true;
                case GeoPolylineArc3 s:
                    points.AddRange(s.Vertices);

                    if (s.TryGetPlane(out GeoPlane3 chain, tolerance))
                    {
                        normals.Add(chain.Normal);
                        return true;
                    }

                    // A chain the library gives no plane is straight along one line, or does not lie in one.
                    return AlongOneLine(s.Vertices, tolerance);
                case GeoSpline3 s:
                    points.AddRange(s.ControlPoints);
                    return true;
                case DxfText s:
                    points.Add(s.Position);
                    normals.Add(s.Normal);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Whether points all lie along one line, or at one point.</summary>
        private static bool AlongOneLine(IReadOnlyList<GeoPoint3> points, Tolerance tolerance)
        {
            GeoPoint3 first = points[0];
            GeoVector3 along = default;
            bool found = false;

            foreach (GeoPoint3 point in points)
            {
                GeoVector3 to = first.GetVectorTo(point);

                if (!found)
                {
                    found = to.TryGetNormal(out along, tolerance) && to.Length > tolerance.EqualPoint;
                    continue;
                }

                if (to.CrossProduct(along).Length > tolerance.EqualPoint)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A shape as it runs on past its ends: a segment as its infinite line, an arc as its circle; any other as it is.</summary>
        private static object Extended(object shape)
        {
            switch (shape)
            {
                case GeoRay3 s:
                    return new GeoXLine3(s.Origin, s.Direction);
                case GeoLine3 s when s.StartPoint.DistanceTo(s.EndPoint) > 0.0:
                    return new GeoXLine3(s.StartPoint, s.Direction);
                case GeoArc3 s:
                    return new GeoCircle3(s.Center, s.Normal, s.Radius);
                default:
                    return shape;
            }
        }

        // The curves an entity is intersected by, run on past their ends where asked.
        private static List<object> Shapes(DxfEntity entity, bool extended)
        {
            IEnumerable<object> shapes = entity.GetGeometry();

            if (extended)
            {
                if (entity is DxfPolyline || entity is DxfPolyline2d || entity is DxfPolyline3d)
                {
                    // An end segment of no length, a vertex given twice, carries nothing on: AutoCAD 2021 goes no further
                    // in. The shapes leave such a segment out, so the vertices are asked.
                    (bool first, bool last) = EndSegments((DxfCurve)entity);
                    shapes = shapes.SelectMany(s => CarriedOn(s, first, last));
                }
                else
                {
                    shapes = shapes.Select(Extended);
                }
            }

            return shapes.SelectMany(Outline).ToList();
        }

        // Whether the first and the last segment of a polyline have a length. A lightweight polyline is asked its vertices:
        // a point at a parameter builds its chain of segments each time, 19 times the cost of the whole intersection of one of
        // 1000 vertices.
        private static (bool First, bool Last) EndSegments(DxfCurve curve)
        {
            if (curve is DxfPolyline light)
            {
                int n = light.NumberOfVertices;
                bool Apart(int i) => light.GetPoint2dAt(i).DistanceTo(light.GetPoint2dAt(i + 1)) > 0.0;
                return (n > 1 && Apart(0), n > 1 && Apart(n - 2));
            }

            double end = curve.EndParam;
            bool Runs(double from) =>
                curve.GetPointAtParameter(from).DistanceTo(curve.GetPointAtParameter(from + 1.0)) > 0.0;
            return (end >= 1.0 && Runs(0.0), end >= 1.0 && Runs(end - 1.0));
        }

        // An open polyline runs on by its end segments, as AutoCAD 2021 carries them: the first back past the start and the
        // last on past the end, a line as its line and an arc as its circle.
        private static IEnumerable<object> CarriedOn(object shape, bool start, bool end)
        {
            List<GeoEdge3> edges = shape is GeoPolyline3 lines
                ? lines.GetEdges().Select(l => new GeoEdge3(l.StartPoint, l.EndPoint)).ToList()
                : (shape as GeoPolylineArc3)?.GetEdges().ToList();

            if (edges == null)
            {
                yield return Extended(shape);
                yield break;
            }

            edges.RemoveAll(e => !(e.StartPoint.DistanceTo(e.EndPoint) > 0.0));
            yield return shape;

            if (edges.Count == 0)
            {
                yield break;
            }

            GeoEdge3 first = edges[0];
            GeoEdge3 last = edges[edges.Count - 1];

            if (start)
            {
                yield return first.IsArc
                    ? Extended(first.ToArc())
                    : new GeoRay3(first.StartPoint, first.EndPoint.GetVectorTo(first.StartPoint));
            }

            if (end)
            {
                yield return last.IsArc
                    ? Extended(last.ToArc())
                    : new GeoRay3(last.EndPoint, last.StartPoint.GetVectorTo(last.EndPoint));
            }
        }

        /// <summary>
        /// The curves a shape is drawn with, as AutoCAD intersects an entity by its curves and edges: a closed polygon, a
        /// face, a triangle or a body by the segments and arcs of its edges, any other shape as it is.
        /// </summary>
        private static IEnumerable<object> Outline(object shape)
        {
            switch (shape)
            {
                case GeoPolygon3 s:
                    return Segments(s.GetEdges());
                case GeoPolygonArc3 s:
                    return EdgePieces(s.GetEdges());
                case GeoTriangle3 s:
                    return Segments(new[] { new GeoLine3(s.A, s.B), new GeoLine3(s.B, s.C), new GeoLine3(s.C, s.A) });
                case GeoFace3 s:
                    return FaceEdges(s);
                case GeoSolid3 s:
                    return s.Faces.SelectMany(FaceEdges);
                default:
                    return new[] { shape };
            }
        }

        /// <summary>The pieces of a chain the library has no intersection of with a shape, to be intersected one by one; null for a shape that is no chain.</summary>
        private static IEnumerable<object> Pieces(object shape)
        {
            switch (shape)
            {
                case GeoPolyline3 s:
                    return Segments(s.GetEdges());
                case GeoPolylineArc3 s:
                    return EdgePieces(s.GetEdges());
                default:
                    return null;
            }
        }

        private static IEnumerable<object> FaceEdges(GeoFace3 face) =>
            Segments(face.Boundary.GetEdges()).Concat(face.Holes.SelectMany(h => Segments(h.GetEdges())));

        private static IEnumerable<object> Segments(IEnumerable<GeoLine3> lines) =>
            lines.Where(l => l.StartPoint.DistanceTo(l.EndPoint) > 0.0).Cast<object>();

        private static IEnumerable<object> EdgePieces(IEnumerable<GeoEdge3> edges) =>
            edges
                .Select(e => e.IsArc ? (object)e.ToArc() : e.ToLine())
                .Where(p => !(p is GeoLine3 l) || l.StartPoint.DistanceTo(l.EndPoint) > 0.0);

        /// <summary>
        /// Where two shapes meet: by the library's <c>GetIntersections(other, tolerance)</c> of the one or of the other, whichever
        /// class has it; else piece by piece where one is a chain; else, for a point, the point where it lies on the other.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown for a pair the library has no intersection of, as a text and a line.</exception>
        private static IEnumerable<GeoPoint3> Meeting(object a, object b, Tolerance tolerance)
        {
            MethodInfo method = CrossingOf(a.GetType(), b.GetType());

            if (method != null)
            {
                return (GeoPoint3[])method.Invoke(a, new[] { b, tolerance });
            }

            method = CrossingOf(b.GetType(), a.GetType());

            if (method != null)
            {
                return (GeoPoint3[])method.Invoke(b, new[] { a, tolerance });
            }

            IEnumerable<object> pieces = Pieces(a);

            if (pieces != null)
            {
                return pieces.SelectMany(p => Meeting(p, b, tolerance)).ToList();
            }

            pieces = Pieces(b);

            if (pieces != null)
            {
                return pieces.SelectMany(p => Meeting(a, p, tolerance)).ToList();
            }

            if (a is GeoPoint3 point)
            {
                return OnShape(point, b, tolerance);
            }

            if (b is GeoPoint3 other)
            {
                return OnShape(other, a, tolerance);
            }

            throw new NotSupportedException(
                "The library has no intersection of a " + a.GetType().Name + " and a " + b.GetType().Name + "."
            );
        }

        /// <summary>A point where it lies on a shape, within the tolerance: by the shape's <c>DistanceTo(GeoPoint3)</c>; none where it lies off it.</summary>
        /// <exception cref="NotSupportedException">Thrown for a shape the library measures no distance to, as a text.</exception>
        private static IEnumerable<GeoPoint3> OnShape(GeoPoint3 point, object shape, Tolerance tolerance)
        {
            MethodInfo distance = shape
                .GetType()
                .GetMethod(
                    "DistanceTo",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(GeoPoint3) },
                    null
                );

            if (distance == null || distance.ReturnType != typeof(double))
            {
                throw new NotSupportedException(
                    "The library measures no distance from a point to a " + shape.GetType().Name + "."
                );
            }

            return (double)distance.Invoke(shape, new object[] { point }) <= tolerance.EqualPoint
                ? new[] { point }
                : new GeoPoint3[0];
        }

        /// <summary>The method <c>GeoPoint3[] GetIntersections(other, Tolerance)</c> of a class of shape for another, found once; null where it has none.</summary>
        private static MethodInfo CrossingOf(Type type, Type other)
        {
            var key = Tuple.Create(type, other);

            lock (Crossings)
            {
                if (!Crossings.TryGetValue(key, out MethodInfo method))
                {
                    method = type.GetMethod(
                        "GetIntersections",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { other, typeof(Tolerance) },
                        null
                    );
                    method = method != null && method.ReturnType == typeof(GeoPoint3[]) ? method : null;
                    Crossings.Add(key, method);
                }

                return method;
            }
        }

        /// <summary>A point added where none of those found is within the tolerance of it.</summary>
        private static void AddOnce(List<GeoPoint3> points, GeoPoint3 point, Tolerance tolerance)
        {
            if (!points.Exists(p => p.IsEqualTo(point, tolerance)))
            {
                points.Add(point);
            }
        }

        /// <summary>The edges of a box longer than the tolerance: twelve, fewer for a box flat along an axis.</summary>
        private static IEnumerable<GeoLine3> Edges(GeoAabb3 box, Tolerance tolerance)
        {
            GeoPoint3 a = box.Min;
            GeoPoint3 b = box.Max;
            var corners = new GeoPoint3[8];

            for (int i = 0; i < 8; i++)
            {
                corners[i] = new GeoPoint3(
                    (i & 1) == 0 ? a.X : b.X,
                    (i & 2) == 0 ? a.Y : b.Y,
                    (i & 4) == 0 ? a.Z : b.Z
                );
            }

            for (int i = 0; i < 8; i++)
            {
                for (int bit = 1; bit < 8; bit <<= 1)
                {
                    int j = i | bit;

                    if (j != i && corners[i].DistanceTo(corners[j]) > tolerance.EqualPoint)
                    {
                        yield return new GeoLine3(corners[i], corners[j]);
                    }
                }
            }
        }

        #endregion

        #region Erasing

        /// <summary>
        /// Erases the entity from its block, as AutoCAD's <c>Erase</c> does: every record of it goes, a POLYLINE's vertices
        /// and end and an INSERT's attributes with it, its handle is not given again, and what pointed at it is seen to when the
        /// file is saved: a GROUP no longer lists it, a list of reactors no longer holds it, and the objects it owned, such as
        /// its extension dictionary, go with it; any other pointer at it, as a table cell's at an attribute definition (331) or
        /// an XRECORD's data, stays where it stands, named in the log once. A record that follows an entity, a VERTEX of a
        /// POLYLINE or an ATTRIB of an INSERT, is taken out of it alone, every other record keeping its handle.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity is in no file, or is erased already; for the SEQEND
        /// that ends a POLYLINE's or an INSERT's records, which the entity keeps.</exception>
        public override void Erase()
        {
            if (Item.Parent != null)
            {
                Item.File.RemoveFollower(Item);
                return;
            }

            if (!IsResident)
            {
                throw new InvalidOperationException(
                    "The " + Item.Type + " is in no file to be erased from: add it to a block first."
                );
            }

            // What may be a leader's note, and the leaders that point at it, read before it goes.
            DxfDatabase database = Item.File.Database;
            IReadOnlyList<string> reactors =
                database != null
                && (this is DxfMText || this is DxfBlockReference || this is DxfTolerance)
                && Item.File.HoldsReactors(Item)
                    ? GetPersistentReactorIds()
                    : null;
            string handle = reactors == null || reactors.Count == 0 ? null : Handle;

            if (!Item.File.Erase(Item))
            {
                throw new InvalidOperationException(
                    "The " + Item.Type + " " + (Handle ?? string.Empty) + " is erased already."
                );
            }

            for (int i = 0; reactors != null && i < reactors.Count; i++)
            {
                if (
                    database.TryGetObject(reactors[i], out DxfDBObject found)
                    && found is DxfLeader leader
                    && !leader.IsErased
                    && DxfDatabase.SameHandle(leader.AnnotationHandle, handle)
                )
                {
                    leader.ForgetNoteSize();
                }
            }
        }

        #endregion

        #region What a class of entity is made of

        /// <summary>The object of a record: the one made for it before, else one of the class its type has, else a <see cref="DxfUnknownEntity"/>.</summary>
        internal static DxfEntity Of(DxfItem item)
        {
            if (item.Wrapper is DxfEntity kept)
            {
                return kept;
            }

            DxfEntity made = DxfEntityTypes.Create(item) ?? new DxfUnknownEntity(item);
            return (DxfEntity)item.KeepWrapper(made);
        }

        /// <summary>
        /// The objects of the records a read looks at once and keeps nothing of, as the display of a drawing reads each entity
        /// once: <see cref="At"/> gives the object the record holds where there is one; else, for a LINE, an ARC, a CIRCLE or
        /// an LWPOLYLINE, whose objects hold nothing a display reads but the record (a polyline's vertices are not read by
        /// it), an object the record does not hold, the same one for every record of its class that follows, aimed at each
        /// in turn; else the object <see cref="Of"/> makes and keeps. A million entities of those four classes had an object
        /// each kept by the display, 24 to 32 bytes of each, 28 MB, which it never read again but through the record. The
        /// record holds no object made here, so the one <see cref="Of"/> makes for it later is the only one anything else
        /// is given: one object for one record, for every reader that keeps it. The object <see cref="At"/> gives is read
        /// before the next record is asked for and let go of: it reads that record from then on.
        /// </summary>
        /// <remarks>
        /// A TEXT, whose object keeps the contexts it read, was tried the same way and left as it was: its contexts were read
        /// again at each REGEN, 6 per cent slower for 8 MB. An object made for each record and let go of, in place of one
        /// aimed at each, made a REGEN of a million entities 7 to 10 per cent slower.
        /// </remarks>
        internal sealed class Glance
        {
            private DxfEntity _line;
            private DxfEntity _arc;
            private DxfEntity _circle;
            private DxfEntity _polyline;

            /// <summary>The object of a record, for a read that keeps nothing of it.</summary>
            /// <param name="item">The record.</param>
            /// <returns>The object the record holds, or one that is aimed at it and held by no record.</returns>
            internal DxfEntity At(DxfItem item)
            {
                if (item.Wrapper is DxfEntity kept)
                {
                    return kept;
                }

                switch (item.Type)
                {
                    case "LINE":
                        return _line = Aimed(_line, item, DxfLine.Unkept);
                    case "ARC":
                        return _arc = Aimed(_arc, item, DxfArc.Unkept);
                    case "CIRCLE":
                        return _circle = Aimed(_circle, item, DxfCircle.Unkept);
                    case "LWPOLYLINE":
                        return _polyline = Aimed(_polyline, item, DxfPolyline.Unkept);
                    default:
                        return Of(item);
                }
            }

            private static DxfEntity Aimed(DxfEntity made, DxfItem item, Func<DxfItem, DxfEntity> make)
            {
                if (made == null)
                {
                    return make(item);
                }

                made.Aim(item);
                return made;
            }
        }

        /// <summary>
        /// Checks that the entity, made in code, can be added to a block, before <see cref="DxfBlockTableRecord.AppendEntity"/>
        /// adds it: an INSERT refuses a block of another file, one not in the file, or one that would insert itself. Nothing
        /// unless the class says otherwise.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown where the class refuses the block.</exception>
        internal virtual void Appending(DxfBlockTableRecord owner) { }

        /// <summary>
        /// Gives a text just added to a drawing that names no style, where the drawing's Standard was renamed, the drawing's
        /// current style, as AutoCAD gives a new text.
        /// </summary>
        internal virtual void NameStyleWhereStandardIsGone() { }

        /// <summary>
        /// Called once <see cref="DxfBlockTableRecord.AppendEntity"/> has written the entity into its block, given whether it was
        /// made in code rather than copied: an IMAGE made in code is given its IMAGEDEF_REACTOR. Nothing unless the class says
        /// otherwise.
        /// </summary>
        internal virtual void Appended(bool madeInCode) { }

        /// <summary>
        /// Gives the SEQEND of an INSERT with attributes or of an old polyline, made now, the drawing's current linetype and
        /// colour (CELTYPE, CECOLOR), as AutoCAD 2021 gives it them: a CELTYPE of DASHED and a CECOLOR of red write
        /// <c>6 DASHED</c> and <c>62 1</c>, CELTYPE Continuous writes it too, ByLayer neither. It is never drawn; its layer
        /// is the entity's.
        /// A CELTYPE naming a linetype the drawing has not is left out.
        /// </summary>
        internal void GiveSeqendCurrentLook()
        {
            DxfDatabase database = IsResident ? Item.File.Database : null;

            if (database == null || RecordCount < 2 || RecordType(RecordCount - 1) != "SEQEND")
            {
                return;
            }

            DxfEntity end = FollowerAt(RecordCount - 1);
            string linetype = database.Celtype;
            DxfColor colour = database.CurrentColor;

            // A CELTYPE read from a file may name a linetype the file has not: the SEQEND is left by layer then.
            if (
                !string.Equals(linetype, "ByLayer", StringComparison.OrdinalIgnoreCase)
                && database.File.LinetypeListed(linetype)
            )
            {
                end.Linetype = linetype;
            }

            if (colour.ColorIndex != 256)
            {
                end.Color = colour;
            }
        }

        /// <summary>
        /// The codes of the type's own groups in the order AutoCAD writes them, a 100 where a subclass marker stands: where a
        /// group the record has not is put. Empty where a class sets none of its own.
        /// </summary>
        private protected virtual IReadOnlyList<int> GroupOrder => NoOrder;

        /// <summary>
        /// Called by the setters of the entity's look of its own (<see cref="Layer"/>, <see cref="Color"/>, <see cref="Linetype"/>
        /// and the others of the look) before they write a change: nothing, but for a table, which merges the rows AutoCAD merges
        /// when it loads a file, as at any edit of it (<see cref="DxfTable"/>).
        /// </summary>
        private protected virtual void LookChanging() { }

        /// <summary>The text of the first group of a code in the type's own part of the record, as the file writes it; null where it has none.</summary>
        private protected string GetString(int code) => Item.File.ValueOf(Item, code);

        /// <summary>The number of the first group of a code in the type's own part, as the reader reads it; the fallback where it has none, or not a finite number.</summary>
        private protected double GetDouble(int code, double fallback) =>
            Numbers.TryRead(GetString(code), out double value) && Guard.IsFinite(value) ? value : fallback;

        /// <summary>The whole number of the first group of a code in the type's own part; the fallback where it has none, or not a whole number.</summary>
        private protected int GetInt(int code, int fallback) =>
            int.TryParse(GetString(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

        /// <summary>
        /// The point in the groups of a code and the codes 10 and 20 above it (10, 20, 30 for the first), as the reader reads
        /// one: a coordinate the record leaves out is nought, and the fallback where it has none of the three.
        /// </summary>
        private protected GeoPoint3 GetPoint(int code, GeoPoint3 fallback)
        {
            bool x = TryNumber(code, out double px);
            bool y = TryNumber(code + 10, out double py);
            bool z = TryNumber(code + 20, out double pz);
            return x || y || z ? new GeoPoint3(px, py, pz) : fallback;
        }

        /// <summary>
        /// The extrusion of the entity (groups 210, 220, 230) as the reader reads it: of unit length, as the file has it where
        /// it is within 1E-12 of that and made so where it is not; (0, 0, 1) where the record gives none, or one of no length.
        /// </summary>
        private protected GeoVector3 GetNormal()
        {
            bool any = TryNumber(210, out double x) | TryNumber(220, out double y) | TryNumber(230, out double z);
            return UnitNormal(any, x, y, z);
        }

        /// <summary>The extrusion of the numbers of the groups 210, 220 and 230 (nought where there is none), as <see cref="GetNormal"/> makes it: (0, 0, 1) where there is none of them or they have no length.</summary>
        private protected static GeoVector3 UnitNormal(bool any, double x, double y, double z)
        {
            double length = Math.Sqrt(x * x + y * y + z * z);

            if (!any || !(length > 0.0) || double.IsInfinity(length))
            {
                return new GeoVector3(0.0, 0.0, 1.0);
            }

            return Math.Abs(length - 1.0) <= 1E-12
                ? new GeoVector3(x, y, z)
                : new GeoVector3(x / length, y / length, z / length);
        }

        /// <summary>Sets the text of a group of the type's own part as it is to be written; null takes it out. Nothing is written where it is as it was.</summary>
        private protected void SetString(int code, string value) =>
            SetGroups(new KeyValuePair<int, string>(code, value));

        /// <summary>Sets a number of the type's own part, written as <see cref="DxfWriter"/> writes one; nothing is written where the number read is the same, to the bit.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the number is not a finite number.</exception>
        private protected void SetDouble(int code, double value, double fallback)
        {
            Guard.Finite(value, nameof(value), "The number has to be a finite number.");

            if (!Same(value, GetDouble(code, fallback)))
            {
                SetString(code, Numbers.Exact(value + 0.0));
            }
        }

        /// <summary>Sets a whole number of the type's own part; nothing is written where the number read is the same.</summary>
        private protected void SetInt(int code, int value, int fallback)
        {
            if (value != GetInt(code, fallback))
            {
                SetString(code, value.ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// Sets a point in the groups of a code and the two above it, each coordinate that differs from the one read, to the
        /// bit, written anew, and the others of the point with it where the record leaves them out; nothing where none differs.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number.</exception>
        private protected void SetPoint(int code, GeoPoint3 value, GeoPoint3 fallback) =>
            SetGroups(PointGroups(code, value, fallback));

        /// <summary>Sets the extrusion (210, 220, 230) to a direction made of unit length, as <see cref="SetPoint"/> sets a point; nothing where it is the one read.</summary>
        /// <exception cref="ArgumentException">Thrown when the direction has no length or is not finite.</exception>
        private protected void SetNormal(GeoVector3 value) => SetGroups(NormalGroups(value));

        /// <summary>The groups that set a point, as <see cref="SetPoint"/> writes them; none where the point is as read.</summary>
        private protected KeyValuePair<int, string>[] PointGroups(int code, GeoPoint3 value, GeoPoint3 fallback)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }

            GeoPoint3 now = GetPoint(code, fallback);
            return Changes(code, new[] { value.X, value.Y, value.Z }, new[] { now.X, now.Y, now.Z });
        }

        /// <summary>The groups that set the extrusion, as <see cref="SetNormal"/> writes them; none where it is as read.</summary>
        private protected KeyValuePair<int, string>[] NormalGroups(GeoVector3 value)
        {
            double length = value.Length;

            if (!value.IsValid || !(length > 0.0) || double.IsInfinity(length))
            {
                throw new ArgumentException(
                    "A normal has to be a direction of finite numbers and some length: " + value + " is not.",
                    nameof(value)
                );
            }

            GeoVector3 unit = Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);

            // A nought below nought, as a mirror's matrix leaves one, is nought: (-0, 0, 1) is the drawing's normal, written as none.
            unit = new GeoVector3(unit.X + 0.0, unit.Y + 0.0, unit.Z + 0.0);
            GeoVector3 now = GetNormal();

            if (Same(unit.X, now.X) && Same(unit.Y, now.Y) && Same(unit.Z, now.Z))
            {
                return new KeyValuePair<int, string>[0];
            }

            // Compared with the groups the record holds, not with the normal read of them: one not of unit length, as
            // (1, 2, 3), is read made so, and a group the same as the new normal read would keep its old number.
            TryNumber(210, out double x);
            TryNumber(220, out double y);
            TryNumber(230, out double z);
            return Changes(210, new[] { unit.X, unit.Y, unit.Z }, new[] { x, y, z });
        }

        /// <summary>
        /// Sets groups of the type's own part in one writing of the record, each the first of its code, where the class's
        /// <see cref="GroupOrder"/> puts one the record has not; the extents of the drawing grown to hold the entity.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void SetGroups(params KeyValuePair<int, string>[] groups)
        {
            if (groups.Length > 0)
            {
                Item.File.SetValues(Item, groups, GroupOrder, true);
            }
        }

        /// <summary>How many records the entity is made of: 1, or a POLYLINE's with its vertices and SEQEND, an INSERT's with its attributes and SEQEND.</summary>
        private protected int RecordCount => Item.File.RecordCount(Item);

        /// <summary>The type of a record of the entity: its own (0), or one that follows it, as VERTEX, ATTRIB or SEQEND.</summary>
        private protected string RecordType(int record) => Item.File.RecordType(Item, record);

        /// <summary>
        /// The groups of the own part of a record of the entity (0 its own, 1 on those that follow it), in their order: from its
        /// first subclass marker other than AcDbEntity, the markers among them, or from its start in a file of R12; outside the
        /// groups of the applications and before the extended data. For runs, as the vertices of a LWPOLYLINE.
        /// </summary>
        private protected IReadOnlyList<DxfTypedValue> GetOwnGroups(int record) => Item.File.OwnGroupsOf(Item, record);

        /// <summary>Sets groups of the own part of a record that follows the entity, as <see cref="SetGroups"/> sets its own, by the class's <see cref="GroupOrder"/>.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void SetGroupsAt(
            int record,
            IReadOnlyList<int> order,
            params KeyValuePair<int, string>[] groups
        )
        {
            if (groups.Length > 0)
            {
                Item.File.SetValuesAt(Item, record, groups, order, true);
            }
        }

        /// <summary>
        /// Replaces every group of some codes in the own part of a record of the entity by the groups given, in one writing:
        /// where the first of those was, or where <see cref="GroupOrder"/> puts the first given where there was none. Nothing is
        /// written where the groups are as they were. For runs, as the vertices of a LWPOLYLINE (10, 20, 40, 41, 42 and 91).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void ReplaceGroups(
            int record,
            IReadOnlyCollection<int> codes,
            params KeyValuePair<int, string>[] groups
        ) => Item.File.ReplaceOwn(Item, record, new HashSet<int>(codes), groups, GroupOrder, true);

        /// <summary>
        /// Drops own-part groups introduced after <paramref name="targetFile"/>'s DXF version using
        /// <see cref="DxfVersionConverter.TrimOwnGroups"/>, doing nothing when every group is already supported.
        /// </summary>
        private protected void TrimToVersion(DxfFile targetFile)
        {
            IReadOnlyList<DxfTypedValue> own = GetOwnGroups(0);
            KeyValuePair<int, string>[] kept = DxfVersionConverter.TrimOwnGroups(Item.Type, own, targetFile);

            if (kept == null)
            {
                return;
            }

            // ReplaceOwn starts strictly after the leading subclass marker (body + 1), so leave that marker
            // out of both the replaced codes and the replacement groups to avoid duplicating group 100.
            int start = own.Count > 0 && own[0].TypeCode == 100 ? 1 : 0;
            var codes = new HashSet<int>();

            for (int i = start; i < own.Count; i++)
            {
                codes.Add(own[i].TypeCode);
            }

            if (start == 1 && kept.Length > 0 && kept[0].Key == 100)
            {
                var body = new KeyValuePair<int, string>[kept.Length - 1];
                Array.Copy(kept, 1, body, 0, body.Length);
                kept = body;
            }

            ReplaceGroups(0, codes, kept);
        }

        /// <summary>
        /// Writes the records that follow the entity anew, as the vertices of a POLYLINE: each of the type and own groups given
        /// (its subclass markers among them, left out in a file of R12), with a handle of its own, the entity as its owner, its
        /// space and layer; its SEQEND kept.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void SetFollowers(IReadOnlyList<KeyValuePair<string, KeyValuePair<int, string>[]>> records)
        {
            var followers = new List<KeyValuePair<string, IList<KeyValuePair<int, string>>>>();

            foreach (KeyValuePair<string, KeyValuePair<int, string>[]> record in records)
            {
                followers.Add(new KeyValuePair<string, IList<KeyValuePair<int, string>>>(record.Key, record.Value));
            }

            Item.File.SetFollowers(Item, followers);
        }

        /// <summary>
        /// The object of a record that follows the entity (1 the first, as <see cref="RecordType"/> counts them): made the first
        /// time it is asked for, by the class registered for its type (<see cref="DxfTypeAttribute"/>), whose factory reads the
        /// entity it follows through <c>item.Parent</c>, else a <see cref="DxfUnknownEntity"/>; the same object while the record
        /// is there, however many are put in or taken out around it. Its reads and writes go to that record (its look and
        /// extended data among them), its <see cref="Owner"/> is this entity, and its <see cref="Erase"/> takes that one
        /// record out. Its object is taken out, erased, when <see cref="SetFollowers"/> or <see cref="SetShape"/> writes all
        /// the records anew.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not that of a record that follows the entity.</exception>
        private protected DxfEntity FollowerAt(int record) => Of(Item.File.FollowerOf(Item, record));

        /// <summary>
        /// Puts an entity made in code among the records that follow this one, before the record at an index (the count of the
        /// records to put it last, before the SEQEND where there is one), as AutoCAD's <c>AppendVertex</c> and
        /// <c>InsertVertexAt</c> put a vertex in: its own groups, look and extended data as made, a new handle, this entity as
        /// its owner, this entity's space and layer, its subclass markers left out in a file of R12. Every other record keeps
        /// its handle and bytes, and the object given stands for the new record from then on, as <see cref="FollowerAt"/> gives it.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is not from 1 to the place of the SEQEND.</exception>
        /// <exception cref="ArgumentException">Thrown when its look has a lineweight or true colour the file's version has not, or
        /// a linetype its table does not list.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the entity given is in a file or follows an entity already, or
        /// this one is erased.</exception>
        private protected void InsertFollowerAt(int record, DxfEntity follower)
        {
            if (follower == null)
            {
                throw new ArgumentNullException(nameof(follower));
            }

            if (follower.Item.Parent != null || follower.IsResident || follower.IsErased)
            {
                throw new InvalidOperationException(
                    "The " + follower.Item.Type + " is of a file or follows an entity already: put in one made in code."
                );
            }

            follower.Bind(Item.File.InsertFollower(Item, record, follower.Item));
        }

        /// <summary>
        /// Sets groups of the own parts of several records of the entity in one writing of it, each record's as
        /// <see cref="SetGroupsAt"/> sets one's, by the order given: every vertex of a POLYLINE moved at the cost of one, where
        /// a <see cref="SetGroupsAt"/> for each would write the whole entity once for each. The handles are kept, and nothing is
        /// written where every value is as it was.
        /// </summary>
        /// <param name="records">For each record to change, its index (0 the entity's own) and its groups.</param>
        /// <param name="order">The codes of the records' own groups in the order AutoCAD writes them, as <see cref="GroupOrder"/>.</param>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void SetGroupsAtMany(
            IReadOnlyList<KeyValuePair<int, KeyValuePair<int, string>[]>> records,
            IReadOnlyList<int> order
        )
        {
            var values = new List<KeyValuePair<int, IList<KeyValuePair<int, string>>>>(records.Count);

            foreach (KeyValuePair<int, KeyValuePair<int, string>[]> record in records)
            {
                values.Add(new KeyValuePair<int, IList<KeyValuePair<int, string>>>(record.Key, record.Value));
            }

            Item.File.SetValuesAtMany(Item, values, order, true);
        }

        /// <summary>The entity this one follows, for a record that follows one (a VERTEX's POLYLINE, an ATTRIB's INSERT); null otherwise.</summary>
        private protected DxfEntity FollowedEntity => Item.Parent == null ? null : Of(Item.Parent);

        /// <summary>Which record of <see cref="FollowedEntity"/> this one is, 1 for the first that follows it, kept as others are put in or taken out; 0 for one that follows none.</summary>
        private protected int FollowerIndex => Item.Parent == null ? 0 : Item.Index;

        /// <summary>
        /// Writes the entity's record anew from a shape, as <see cref="DxfWriter"/> writes the shape: its geometric groups from
        /// the shape, every other group kept as it was and in its order. The shape has to be written as the entity's own type:
        /// a <see cref="DxfLine"/> takes a <see cref="GeoLine3"/>.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the shape is written as another type, or cannot be written.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the entity is erased.</exception>
        private protected void SetShape(object shape, object sameAs = null)
        {
            if (shape == null)
            {
                throw new ArgumentNullException(nameof(shape));
            }

            string type = Item.File.TypeWritten(shape);

            if (type != Item.Type)
            {
                throw new ArgumentException(
                    "A "
                        + shape.GetType().Name
                        + " is written as a "
                        + type
                        + ", and a "
                        + GetType().Name
                        + " is a "
                        + Item.Type
                        + ".",
                    nameof(shape)
                );
            }

            Item.File.SetShape(Item, shape, null, false, sameAs);
        }

        /// <summary>The thickness (39), nought where the record gives none.</summary>
        private protected double GetThickness() => Item.Thickness;

        /// <summary>Sets the thickness (39) where the type has one, as the file writes it; nought takes it out.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the thickness is not a finite number.</exception>
        private protected void SetThickness(double value)
        {
            Guard.Finite(value, nameof(value), "A thickness has to be a finite number.");

            if (!Same(value, GetThickness()))
            {
                Item.Thickness = value;
            }
        }

        /// <summary>
        /// A part of the entity exploded, a shape made an entity in no file as <see cref="DxfWriter"/> writes it, with the entity's
        /// look (layer, colour, true colour, linetype and its scale, lineweight, visibility) and, a LINE or an ARC, its thickness.
        /// </summary>
        private protected DxfEntity PartOf(object shape) => PartOf(shape, new Look(this), GetThickness());

        /// <summary>A part as <see cref="PartOf(object)"/> makes it, of a look and a thickness read once for all the parts.</summary>
        private protected static DxfEntity PartOf(object shape, Look look, double thickness)
        {
            DxfEntity made = look.Made(shape);

            if (!Same(thickness, 0.0) && (made.Item.Type == "LINE" || made.Item.Type == "ARC"))
            {
                made.Item.Thickness = thickness;
            }

            return made;
        }

        /// <summary>Gives a part made in no file the entity's look: its layer, colour, true colour, linetype and its scale, lineweight and visibility.</summary>
        private protected void GiveLook(DxfEntity made) => new Look(this).GiveTo(made);

        /// <summary>
        /// The look of an entity, read once (each read of a polyline's reads its record, every vertex of it): its layer, colour,
        /// true colour, linetype and its scale, lineweight and visibility, given to the parts it is exploded into.
        /// </summary>
        private protected sealed class Look
        {
            private readonly string _layer;
            private readonly int _colorIndex;
            private readonly int? _trueColor;
            private readonly string _linetype;
            private readonly double _linetypeScale;
            private readonly DxfLineWeight _lineWeight;
            private readonly bool _visible;

            internal Look(DxfEntity of)
            {
                _layer = of.Layer;
                _colorIndex = of.ColorIndex;
                _trueColor = of.TrueColor;
                _linetype = of.Linetype;
                _linetypeScale = of.LinetypeScale;
                _lineWeight = of.LineWeight;
                _visible = of.Visible;
            }

            /// <summary>
            /// Whether the setters take the entity's own look, its colour an index from 0 to 256, its lineweight one of AutoCAD's
            /// and its layer a name AutoCAD takes, so that it is given in one writing; one read from a file that breaks their
            /// rules is given as the setters give it, which refuse it as before.
            /// </summary>
            private bool Taken
            {
                get
                {
                    int weight = (int)_lineWeight;
                    return _colorIndex >= 0
                        && _colorIndex <= 256
                        && ((weight >= -3 && weight <= -1) || DxfShape.IsLineweight(weight))
                        && DxfFile.IsLayerName(_layer);
                }
            }

            /// <summary>
            /// A part made in no file of a shape, with the look written in the one writing of its record that makes it, as
            /// <see cref="GiveTo"/> gives it one group at a time: its layer, and its linetype, colour, lineweight and true colour
            /// where they are not those of an entity made new; then its linetype scale and visibility where they are not. A
            /// look the setters refuse, read from a file that breaks their rules, is given by <see cref="GiveTo"/>, which
            /// refuses it as before.
            /// </summary>
            internal DxfEntity Made(object shape)
            {
                if (!Taken)
                {
                    DxfEntity given = Of(DxfFile.Detached(shape));
                    GiveTo(given);
                    return given;
                }

                DxfEntity made = Of(
                    DxfFile.Detached(
                        shape,
                        _layer,
                        _colorIndex != 256 ? _colorIndex : (int?)null,
                        _trueColor,
                        !string.Equals(_linetype, "ByLayer", StringComparison.Ordinal) ? _linetype : null,
                        _lineWeight != DxfLineWeight.ByLayer ? (int)_lineWeight : (int?)null
                    )
                );

                if (!Same(_linetypeScale, 1.0))
                {
                    made.LinetypeScale = _linetypeScale;
                }

                if (!_visible)
                {
                    made.Visible = false;
                }

                return made;
            }

            /// <summary>
            /// Gives a part made in no file the look, in the order <see cref="GiveLook"/> always gave it.
            /// </summary>
            internal void GiveTo(DxfEntity made)
            {
                made.Layer = _layer;
                made.ColorIndex = _colorIndex;
                made.TrueColor = _trueColor;
                made.Linetype = _linetype;
                made.LinetypeScale = _linetypeScale;
                made.LineWeight = _lineWeight;
                made.Visible = _visible;
            }
        }

        /// <summary>
        /// The parts of a chain the entity is read as (a polyline): a LINE or an ARC for each edge of each of its shapes, in their
        /// order, an edge of no length left out, as AutoCAD's <c>Explode</c> gives a polyline's. Given the normal of the
        /// polyline's plane, each LINE and ARC is on it, as AutoCAD gives them its 210, so that their walls stand up the way
        /// the polyline's do: an ARC about it, its angles in that normal's own system, from the end of its edge where the edge
        /// runs clockwise about it, as ezdxf's <c>virtual_entities</c> gives it. Given the polyline's vertices in the world, two
        /// arcs that meet at a point no vertex stands on are one segment, one ARC: a closed polyline of two vertices, which
        /// <see cref="DxfReader"/> reads with its arc cut in two, explodes into one part for each segment, a donut into two
        /// half circles.
        /// </summary>
        private protected List<DxfEntity> ChainParts(GeoVector3? normal, IReadOnlyList<GeoPoint3> vertices)
        {
            var parts = new List<DxfEntity>();
            double tolerance = Tolerance.Default.EqualPoint;
            var look = new Look(this);
            double thickness = GetThickness();

            // The vertices in cells as wide as the tolerance, shifted by the first vertex so large coordinates do not overflow long.
            Dictionary<(long, long, long), List<GeoPoint3>> cells = null;
            GeoPoint3 origin = vertices != null && vertices.Count > 0 ? vertices[0] : GeoPoint3.Origin;
            bool useLinear = false;

            bool TryCell(GeoPoint3 point, out (long, long, long) key)
            {
                double dx = (point.X - origin.X) / tolerance;
                double dy = (point.Y - origin.Y) / tolerance;
                double dz = (point.Z - origin.Z) / tolerance;

                if (!(Math.Abs(dx) < 4E18) || !(Math.Abs(dy) < 4E18) || !(Math.Abs(dz) < 4E18))
                {
                    key = default((long, long, long));
                    return false;
                }

                key = ((long)Math.Floor(dx), (long)Math.Floor(dy), (long)Math.Floor(dz));
                return true;
            }

            bool OnVertex(GeoPoint3 point)
            {
                if (!useLinear && cells == null)
                {
                    cells = new Dictionary<(long, long, long), List<GeoPoint3>>();

                    foreach (GeoPoint3 vertex in vertices)
                    {
                        if (!TryCell(vertex, out (long, long, long) key))
                        {
                            useLinear = true;
                            cells = null;
                            break;
                        }

                        if (!cells.TryGetValue(key, out List<GeoPoint3> cell))
                        {
                            cells.Add(key, cell = new List<GeoPoint3>());
                        }

                        cell.Add(vertex);
                    }
                }

                if (useLinear || !TryCell(point, out (long, long, long) cellKey))
                {
                    foreach (GeoPoint3 vertex in vertices)
                    {
                        if (vertex.DistanceTo(point) <= tolerance)
                        {
                            return true;
                        }
                    }

                    return false;
                }

                long x = cellKey.Item1;
                long y = cellKey.Item2;
                long z = cellKey.Item3;

                for (long i = x - 1; i <= x + 1; i++)
                {
                    for (long j = y - 1; j <= y + 1; j++)
                    {
                        for (long k = z - 1; k <= z + 1; k++)
                        {
                            if (cells.TryGetValue((i, j, k), out List<GeoPoint3> cell))
                            {
                                foreach (GeoPoint3 vertex in cell)
                                {
                                    if (vertex.DistanceTo(point) <= tolerance)
                                    {
                                        return true;
                                    }
                                }
                            }
                        }
                    }
                }

                return false;
            }

            void Edges(IEnumerable<GeoEdge3> chain)
            {
                List<GeoEdge3> edges = chain.ToList();

                for (int i = 0; i < edges.Count; i++)
                {
                    GeoEdge3 edge = edges[i];

                    if (
                        vertices != null
                        && edge.IsArc
                        && i + 1 < edges.Count
                        && edges[i + 1].IsArc
                        && !OnVertex(edge.EndPoint)
                    )
                    {
                        // The two halves of one arc, cut where no vertex is: one ARC from the start of the first to the end of the second.
                        GeoArc3 first = edge.ToArc();
                        parts.Add(
                            ArcOn(
                                first.Center,
                                first.Normal,
                                first.Radius,
                                edge.StartPoint,
                                edges[i + 1].EndPoint,
                                normal ?? first.Normal,
                                look,
                                thickness
                            )
                        );
                        i++;
                    }
                    else if (edge.StartPoint.DistanceTo(edge.EndPoint) > tolerance)
                    {
                        parts.Add(PartOn(edge.IsArc ? (object)edge.ToArc() : edge.ToLine(), normal, look, thickness));
                    }
                }
            }

            void Line(GeoLine3 line)
            {
                if (line.Length > tolerance)
                {
                    parts.Add(PartOn(line, normal, look, thickness));
                }
            }

            foreach (object shape in Item.Shapes)
            {
                switch (shape)
                {
                    case GeoPolylineArc3 chain:
                        Edges(chain.GetEdges());
                        break;
                    case GeoPolygonArc3 ring:
                        Edges(ring.GetEdges());
                        break;
                    case GeoPolyline3 lines:
                        foreach (GeoLine3 line in lines.GetEdges())
                        {
                            Line(line);
                        }

                        break;
                    case GeoPolygon3 polygon:
                        foreach (GeoLine3 line in polygon.GetEdges())
                        {
                            Line(line);
                        }

                        break;
                    case GeoLine3 line:
                        Line(line);
                        break;
                    case GeoArc3 _:
                    case GeoCircle3 _:
                        parts.Add(PartOn(shape, normal, look, thickness));
                        break;
                }
            }

            // Each part takes the polyline's extended data, its hyperlinks (PE_URL) among it, as AutoCAD's Explode gives it.
            IReadOnlyList<DxfTypedValue> data = XData;

            if (data.Count > 0)
            {
                foreach (DxfEntity part in parts)
                {
                    part.WriteXData(data, false);
                }
            }

            return parts;
        }

        /// <summary>
        /// A part of <see cref="ChainParts"/> (<see cref="PartOf(object)"/>) on the normal of the polyline's plane: a LINE given
        /// it, an ARC made about it, its ends kept, from its end where it runs the other way about; any other part, or one of no
        /// normal given, as <see cref="PartOf(object)"/> makes it, of the look and thickness read once for all the parts.
        /// </summary>
        private static DxfEntity PartOn(object shape, GeoVector3? normal, Look look, double thickness)
        {
            if (normal == null)
            {
                return PartOf(shape, look, thickness);
            }

            GeoVector3 up = normal.Value;

            // An arc off the world's plane is made on the normal at once, rather than made and made again.
            if (shape is GeoArc3 bulge && !(up.X == 0.0 && up.Y == 0.0 && up.Z == 1.0))
            {
                return ArcOn(
                    bulge.Center,
                    bulge.Normal,
                    bulge.Radius,
                    bulge.StartPoint,
                    bulge.EndPoint,
                    up,
                    look,
                    thickness
                );
            }

            DxfEntity part = PartOf(shape, look, thickness);

            switch (part)
            {
                case DxfLine line:
                    line.Normal = up;
                    return part;
                case DxfArc arc
                    when !(Same(arc.Normal.X, up.X) && Same(arc.Normal.Y, up.Y) && Same(arc.Normal.Z, up.Z)):
                    return ArcOn(arc.Center, arc.Normal, arc.Radius, arc.StartPoint, arc.EndPoint, up, look, thickness);
                default:
                    return part;
            }
        }

        /// <summary>
        /// An ARC in no file about a centre on a normal (<paramref name="up"/>), with the entity's look and thickness, from one
        /// end to the other counter-clockwise about it: from its start where it ran that way about its own normal, else from its
        /// end; its angles in the system of the normal.
        /// </summary>
        private static DxfEntity ArcOn(
            GeoPoint3 center,
            GeoVector3 own,
            double radius,
            GeoPoint3 start,
            GeoPoint3 end,
            GeoVector3 up,
            Look look,
            double thickness
        )
        {
            bool back = own.DotProduct(up) < 0.0;
            GeoPoint3 middle = WorldToOcs(up, center);
            GeoPoint3 from = WorldToOcs(up, back ? end : start);
            GeoPoint3 to = WorldToOcs(up, back ? start : end);
            var arc = new DxfArc(
                center,
                up,
                radius,
                Math.Atan2(from.Y - middle.Y, from.X - middle.X),
                Math.Atan2(to.Y - middle.Y, to.X - middle.X)
            );
            look.GiveTo(arc);
            arc.Thickness = thickness;
            return arc;
        }

        /// <summary>
        /// Copies of the entities of a block placed by a transformation, as the parts of an entity drawn by the block (a
        /// dimension's <c>*D</c>, a table's <c>*T</c>) exploded: each moved as <see cref="GetTransformedCopy"/> moves it; one its
        /// class cannot hold so placed, or of a type the library keeps as it is, left out, said in the log at Debug.
        /// </summary>
        private protected List<DxfEntity> PlacedCopies(DxfBlockTableRecord block, GeoTransform3 placing)
        {
            var parts = new List<DxfEntity>();
            int left = 0;

            foreach (DxfEntity entity in block)
            {
                try
                {
                    DxfEntity copy = entity.TransformedCopy(placing, false);
                    (copy as DxfMText)?.Unlink();
                    parts.Add(copy);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    left++;
                }
            }

            if (left > 0)
            {
                GeometryHelperLog.Debug(
                    "DxfEntity: "
                        + left.ToString(CultureInfo.InvariantCulture)
                        + " entities of the block "
                        + block.Name
                        + " could not be placed, and were left out of the "
                        + Item.Type
                        + " exploded."
                );
            }

            return parts;
        }

        /// <summary>
        /// The text style of a name of the entity's drawing, letters of either case the same: of the drawing it is in, or of the
        /// one a copy in no file was made from; null where that drawing has none of the name, or there is no drawing.
        /// </summary>
        private protected DxfTextStyleTableRecord TextStyleNamed(string name)
        {
            DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
            return database?.TextStyleTable.Named(name) as DxfTextStyleTableRecord;
        }

        /// <summary>
        /// The style an entity made in code that names none (<paramref name="written"/>, its group 7) is given as it joins a
        /// drawing whose first text style is not Standard, where a file would read it as of that one: Standard, and the current
        /// style where the drawing has no Standard; null where it needs none.
        /// </summary>
        private protected string CurrentStyleInPlaceOfStandard(string written)
        {
            if (
                !string.IsNullOrEmpty(written)
                || !IsResident
                || string.Equals(Item.File.FirstTextStyle(), "Standard", StringComparison.OrdinalIgnoreCase)
            )
            {
                return null;
            }

            if (TextStyleNamed("Standard") != null)
            {
                return "Standard";
            }

            DxfDatabase database = Item.File.Database;
            string current = database?.Textstyle;
            return current != null && database.TextStyleTable.Has(current) ? current : null;
        }

        /// <summary>
        /// The name a text style set by its name is written by (group 7): the name the drawing's table gives the style, for an
        /// entity of a drawing; the name given, for one in no drawing, which <see cref="DxfBlockTableRecord.AppendEntity"/> checks.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the name is one AutoCAD does not take, or the entity's drawing has no
        /// text style of it.</exception>
        private protected string TextStyleToWrite(string name, string parameter)
        {
            if (!Item.File.TakesBarName("STYLE", name, false) && !AsksForTextStyle(name))
            {
                DxfSymbolTable.CheckName(name, parameter);
            }

            if (!IsResident)
            {
                return name;
            }

            DxfTextStyleTableRecord style = TextStyleNamed(name);

            if (style == null)
            {
                DxfDatabase database = Item.File.Database;
                style =
                    database != null && database.Resolved(database.TextStyleTable, name) ? TextStyleNamed(name) : null;
            }

            return (
                style ?? throw new ArgumentException("The drawing has no text style named " + name + ".", parameter)
            ).Name;
        }

        // A name with a | the drawing has no record of yet may be one its MissingNameResolver adds, as x|zs of the drawing a
        // small one was read from.
        private bool AsksForTextStyle(string name) =>
            IsResident
            && name.IndexOf('|') > 0
            && Item.File.Database is DxfDatabase database
            && database.Resolved(database.TextStyleTable, name)
            && database.TextStyleTable.Has(name);

        /// <summary>The name of a text style set as its record: one of a drawing, not erased, of the entity's own where it is in one.</summary>
        /// <exception cref="ArgumentNullException">Thrown when the record is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the record is erased, in no drawing, or of another drawing than the entity's.</exception>
        private protected string TextStyleOf(DxfTextStyleTableRecord style, string parameter)
        {
            if (style == null)
            {
                throw new ArgumentNullException(parameter);
            }

            if (style.IsErased || !style.IsResident)
            {
                throw new ArgumentException(
                    "The text style "
                        + style.Name
                        + " is erased or in no drawing: give a style of a drawing's text style table.",
                    parameter
                );
            }

            if (IsResident && style.Item.File != Item.File)
            {
                throw new ArgumentException(
                    "The text style " + style.Name + " is of another drawing than the " + Item.Type + ".",
                    parameter
                );
            }

            return style.Name;
        }

        /// <summary>
        /// Refuses a text style (group 7, as written) the text style table of a drawing an entity is added to does not list,
        /// unless the entity is a copy of another drawing (<paramref name="origin"/>) that has it, which is copied with it;
        /// nothing for no style, a style of no name (read as Standard) or no drawing.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the drawing has no text style of the name, nor is given it.</exception>
        private protected static void CheckTextStyle(DxfFile file, DxfFile origin, string style, string parameter)
        {
            if (string.IsNullOrEmpty(style) || file == null)
            {
                return;
            }

            string name = DxfReader.NameOf(style);

            foreach (DxfItem item in file.TableItems("STYLE"))
            {
                if (
                    string.Equals(
                        DxfReader.NameOf(item.File.ValueOf(item, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return;
                }
            }

            // A copy of another drawing takes the style with it where that drawing has it, as AutoCAD's deep clone does.
            if (file.CopiesRecordFrom(origin, "STYLE", name))
            {
                return;
            }

            throw new ArgumentException(
                "The text style " + name + " is not in the file's text style table.",
                parameter
            );
        }

        // Clone and GetTransformedCopy give no copy of an erased entity; the splits and offsets of curves, which copy too, run on
        // one, as AutoCAD 2021's do.
        private void RefuseCopyOfErased()
        {
            if (IsErased)
            {
                throw new InvalidOperationException(
                    "The " + Item.Type + " " + (Handle ?? string.Empty) + " is erased, and is not copied."
                );
            }
        }

        /// <summary>A copy of the entity in no file, of the same class, as <see cref="GetTransformedCopy"/> gives one; of an erased one too.</summary>
        private protected DxfEntity Copy()
        {
            DxfItem copy = Item.File.CopyOf(Item);

            // The copy is of the entity's own class, whatever the classes registered for its type would make of a record that
            // follows no entity: a VERTEX copied is the vertex it was, not an unknown entity.
            var made = (DxfEntity)copy.KeepWrapper(SameClass(copy) ?? Of(copy));
            made.Copied(this);
            CarryContextsTo(made);
            CarryHistoryTo(made);
            return made;
        }

        // A copy of a 3DSOLID in no file carries the history of its original, to be written once it is added to a drawing:
        // the original may be moved or erased by then.
        private void CarryHistoryTo(DxfEntity copy)
        {
            if (Item.Type == "3DSOLID")
            {
                copy.Item.CopiedHistory = Item.CopiedHistory?.Copy()
                    ?? Item.File.NamingDrawing?.HistoryOf(GetOwnGroups(0).FirstOrDefault(g => g.TypeCode == 350).Value);
            }
        }

        /// <summary>
        /// The contexts a copy in no file carries, its own and its ATTRIBs', as it is added to a drawing, each by the index of its
        /// record (0 the entity's own), for <see cref="DxfDBObject.WriteCopiedContexts"/> to write once it is added, on the
        /// scales of their names where the drawing is another; for a drawing that holds no list of scales, none, the copy given
        /// the placing it is read at by <see cref="LeaveContexts"/>, once the drawing is seen to take it. Null where it carries
        /// none.
        /// </summary>
        internal List<KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>> TakeCopiedContexts(DxfFile target)
        {
            DxfItem item = Item;
            List<KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>> carried = null;

            if (item.CopiedContexts != null)
            {
                carried = new List<KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>>
                {
                    new KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>(0, item.CopiedContexts),
                };
            }

            foreach (DxfItem follower in item.Followers ?? new List<DxfItem>())
            {
                if (follower?.CopiedContexts != null)
                {
                    (carried = carried ?? new List<KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>>()).Add(
                        new KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>(
                            follower.Index,
                            follower.CopiedContexts
                        )
                    );
                }
            }

            if (carried == null)
            {
                return null;
            }

            if (item.File.Origin == target)
            {
                return carried;
            }

            // Checked first, so that a copy refused is left as it was. Another drawing takes the contexts on its own scales
            // (check D35d), but one that holds no list of scales.
            target.CheckAdopt(item);

            if (item.File.Origin != null && HoldsScales(target))
            {
                return carried;
            }

            LeaveContexts();
            return null;
        }

        /// <summary>
        /// Gives a copy that carries contexts, as it is added to a drawing that holds no list of scales, the placing it is read at,
        /// its contexts left behind: those of its records taken out (<see cref="ClearCopiedContexts"/>) unless the class says
        /// otherwise.
        /// </summary>
        private protected virtual void LeaveContexts() => ClearCopiedContexts();

        /// <summary>Takes out the contexts the entity carries and those its records that follow it carry.</summary>
        private protected void ClearCopiedContexts()
        {
            Item.CopiedContexts = null;
            CopiedView = null;

            foreach (DxfItem follower in Item.Followers ?? new List<DxfItem>())
            {
                if (follower != null)
                {
                    follower.CopiedContexts = null;
                }
            }
        }

        /// <summary>
        /// Gives a copy what the entity holds outside its records, as a dimension in no drawing the records set on it, which it
        /// takes to their namesakes when it is appended; nothing unless the class says otherwise.
        /// </summary>
        private protected virtual void Copied(DxfEntity original) { }

        private static readonly Dictionary<Type, ConstructorInfo> RecordConstructors =
            new Dictionary<Type, ConstructorInfo>();

        /// <summary>An object of the entity's own class for a record, through the constructor every class has of a record; null where it has none.</summary>
        private DxfEntity SameClass(DxfItem item)
        {
            Type type = GetType();
            ConstructorInfo constructor;

            lock (RecordConstructors)
            {
                if (!RecordConstructors.TryGetValue(type, out constructor))
                {
                    constructor = type.GetConstructor(
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                        null,
                        new[] { typeof(DxfItem) },
                        null
                    );
                    RecordConstructors.Add(type, constructor);
                }
            }

            return constructor == null ? null : (DxfEntity)constructor.Invoke(new object[] { item });
        }

        /// <summary>
        /// The axes of the system of an extrusion by the arbitrary axis algorithm of the DXF reference, as the reader works
        /// them out: x is the world y crossed with the normal where x and y of the normal are both less than 1/64 from nought,
        /// and the world z crossed with it otherwise; y is the normal crossed with x.
        /// </summary>
        private protected static void OcsAxes(GeoVector3 normal, out GeoVector3 u, out GeoVector3 v)
        {
            double nx = normal.X;
            double ny = normal.Y;
            double nz = normal.Z;

            if (nx == 0.0 && ny == 0.0 && nz == 1.0)
            {
                u = new GeoVector3(1.0, 0.0, 0.0);
                v = new GeoVector3(0.0, 1.0, 0.0);
                return;
            }

            bool nearZ = Math.Abs(nx) < 1.0 / 64.0 && Math.Abs(ny) < 1.0 / 64.0;
            double ax = nearZ ? nz : -ny;
            double ay = nearZ ? 0.0 : nx;
            double az = nearZ ? -nx : 0.0;
            double length = Math.Sqrt(ax * ax + ay * ay + az * az);
            u = new GeoVector3(ax / length, ay / length, az / length);

            double bx = ny * u.Z - nz * u.Y;
            double by = nz * u.X - nx * u.Z;
            double bz = nx * u.Y - ny * u.X;
            length = Math.Sqrt(bx * bx + by * by + bz * bz);
            v = new GeoVector3(bx / length, by / length, bz / length);
        }

        /// <summary>
        /// A unit vector perpendicular to <paramref name="direction"/> in the plane of <paramref name="normal"/>, falling back to
        /// the first arbitrary-axis vector of <paramref name="direction"/> when <paramref name="normal"/> and
        /// <paramref name="direction"/> are nearly parallel.
        /// </summary>
        private protected static GeoVector3 SideUnit(GeoVector3 normal, GeoVector3 direction)
        {
            GeoVector3 cross = normal.CrossProduct(direction);

            if (cross.Length > 1E-12)
            {
                return DxfOcsTransform.Normalized(cross);
            }

            OcsAxes(direction, out GeoVector3 sideUnit, out _);
            return sideUnit;
        }

        /// <summary>A unit vector along a three-number extrusion, or the world z axis where it has no length.</summary>
        internal static GeoVector3 UnitNormal(double[] normal)
        {
            double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
            return length > 0.0
                ? new GeoVector3(normal[0] / length, normal[1] / length, normal[2] / length)
                : new GeoVector3(0.0, 0.0, 1.0);
        }

        /// <summary>A point of the system of an extrusion in the world, as the reader takes one there; the point itself for the extrusion (0, 0, 1).</summary>
        internal static GeoPoint3 OcsToWorld(GeoVector3 normal, GeoPoint3 point)
        {
            if (normal.X == 0.0 && normal.Y == 0.0 && normal.Z == 1.0)
            {
                return point;
            }

            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            return new GeoPoint3(
                u.X * point.X + v.X * point.Y + normal.X * point.Z,
                u.Y * point.X + v.Y * point.Y + normal.Y * point.Z,
                u.Z * point.X + v.Z * point.Y + normal.Z * point.Z
            );
        }

        /// <summary>A point of the world in the system of an extrusion; the point itself for the extrusion (0, 0, 1).</summary>
        internal static GeoPoint3 WorldToOcs(GeoVector3 normal, GeoPoint3 point)
        {
            if (normal.X == 0.0 && normal.Y == 0.0 && normal.Z == 1.0)
            {
                return point;
            }

            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            return new GeoPoint3(
                u.X * point.X + u.Y * point.Y + u.Z * point.Z,
                v.X * point.X + v.Y * point.Y + v.Z * point.Z,
                normal.X * point.X + normal.Y * point.Y + normal.Z * point.Z
            );
        }

        /// <summary>The groups of several setters together, to be set by one <see cref="SetGroups"/>, in one writing of the record.</summary>
        private protected static KeyValuePair<int, string>[] Join(params KeyValuePair<int, string>[][] parts)
        {
            var all = new List<KeyValuePair<int, string>>();

            foreach (KeyValuePair<int, string>[] part in parts)
            {
                all.AddRange(part);
            }

            return all.ToArray();
        }

        /// <summary>Whether two numbers are the same to the bit.</summary>
        private protected static bool Same(double a, double b) =>
            BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        private bool TryNumber(int code, out double value)
        {
            if (Numbers.TryRead(GetString(code), out value) && Guard.IsFinite(value))
            {
                return true;
            }

            value = 0.0;
            return false;
        }

        /// <summary>The groups of a code and those 10 and 20 above it whose numbers differ, to the bit, and those the record leaves out with them.</summary>
        private KeyValuePair<int, string>[] Changes(int code, double[] values, double[] now)
        {
            bool differs = false;

            // A nought below nought, as a mirror's matrix leaves one, is nought: it changes nothing.
            for (int i = 0; i < values.Length; i++)
            {
                values[i] += 0.0;
                differs |= !Same(values[i], now[i]);
            }

            if (!differs)
            {
                return new KeyValuePair<int, string>[0];
            }

            var changes = new List<KeyValuePair<int, string>>();

            for (int i = 0; i < values.Length; i++)
            {
                int at = code + 10 * i;

                if (!Same(values[i], now[i]) || GetString(at) == null)
                {
                    changes.Add(new KeyValuePair<int, string>(at, Numbers.Exact(values[i] + 0.0)));
                }
            }

            return changes.ToArray();
        }

        #endregion

        /// <summary>
        /// Gives the entity as a line for debugging: its type, its handle and its layer.
        /// </summary>
        /// <returns>The entity as a line, such as <c>LINE 2F on steel</c>.</returns>
        public override string ToString() =>
            Item.Type + (Handle != null ? " " + Handle : string.Empty) + " on " + Layer;
    }
}
