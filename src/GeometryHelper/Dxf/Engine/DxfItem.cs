using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An entity of a <see cref="DxfFile"/>: its type, its look as its record writes it, every group of it as the file has it,
    /// and the library's shapes for it, read from the file the first time they are asked for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Shapes"/> is what <see cref="DxfReader"/> reads of the entity, with its options left at their defaults and
    /// the INSERT placing nothing: a <see cref="Geometry.GeoLine3"/> for a LINE, a <see cref="Geometry.GeoPolygonArc3"/> for
    /// a closed LWPOLYLINE with bulges, a <see cref="DxfText"/> for a TEXT, a <see cref="DxfInsert"/> for an INSERT, and none
    /// for a HATCH, a DIMENSION and the other types the reader does not read, which the file keeps as they are.
    /// <see cref="Shape"/> is the one shape of an entity read as one, which is nearly every entity read.
    /// </para>
    /// <para>
    /// The look is the groups of the record as written, so that what is read can be written back as it was: a colour BYBLOCK
    /// is the colour 0 and BYLAYER 256, where <see cref="DxfShape.Color"/> reads both as none; a lineweight by layer is
    /// -1; a layer is spelled with any space around it and any escape in it. Nothing is taken from a block: a LINE of a block
    /// on layer 0 is on layer 0.
    /// </para>
    /// <para>
    /// An entity of model space or paper space can be changed: its <see cref="Shape"/>, its layer, colour, true colour,
    /// linetype, lineweight and thickness are set, and its record is written anew, every group the change is not about kept
    /// as the file had it. A setter given the value its getter gives changes nothing. An entity of a block cannot be changed
    /// yet, nor one removed from its space.
    /// </para>
    /// </remarks>
    internal sealed class DxfItem
    {
        private static readonly IReadOnlyList<object> NoShapes = new ReadOnlyCollection<object>(new object[0]);

        private readonly DxfFile _ownFile;
        private readonly int _first;
        private string _block;
        private object _wrapper;
        private string _handle;
        private DxfFile.Look _look;

        // The shapes read: null before they are; the one shape itself, bare, for the entity of one shape, which nearly every
        // entity read is (a million of them held a list of one each, 24 bytes of a million, and made an enumerator of 48 for
        // every walk of it); else the read-only list of none or of several. A list is told from a shape by its type, one of
        // two the item makes: see IsList.
        private object _shapes;
        private Extras _extras;

        // How many records the entity is made of, and in the bits above them whether it was removed, is hidden, is in paper
        // space, is known to have no width and holds a transparency: five flags in the four bytes of the count, which took the
        // object from 104 bytes to 96, a million of them in a drawing of 1 000 000 entities. A flag is changed by a compare and swap, so that two
        // threads changing two of them, which were three bytes of their own, lose neither.
        private int _countAndFlags;

        private const int CountMask = 0x07FFFFFF;
        private const int TransparencyFlag = 0x08000000;
        private const int PaperFlag = 0x10000000;
        private const int RemovedFlag = 0x20000000;
        private const int HiddenFlag = 0x40000000;
        private const int NoWidthFlag = unchecked((int)0x80000000);

        private bool Has(int flag) => (Volatile.Read(ref _countAndFlags) & flag) != 0;

        private void SetFlag(int flag, bool on)
        {
            int seen;
            int set;

            do
            {
                seen = Volatile.Read(ref _countAndFlags);
                set = on ? seen | flag : seen & ~flag;

                if (set == seen)
                {
                    return;
                }
            } while (Interlocked.CompareExchange(ref _countAndFlags, set, seen) != seen);
        }

        internal DxfItem(DxfFile file, int first, int count, string type, string block)
        {
            _ownFile = file;
            _first = first;
            _countAndFlags = count & CountMask;
            _block = block;
            Type = type;
        }

        /// <summary>An entity added to the file, its records its own.</summary>
        internal DxfItem(DxfFile file, DxfFile.Piece piece, string type)
        {
            _ownFile = file;
            _first = -1;
            Piece = piece;
            Type = type;
        }

        /// <summary>
        /// A record that follows an entity, an ATTRIB of an INSERT, seen as an entity of its own: its one record is that record
        /// of the entity's, read and written through the entity, and it is erased with it.
        /// </summary>
        internal DxfItem(DxfItem parent, int index)
        {
            _ownFile = parent._file;
            _first = -1;
            _block = parent._block;
            Parent = parent;
            Index = index;
            IsPaper = parent.IsPaper;
            Type = _file.RecordType(parent, index);
        }

        /// <summary>
        /// The file the item's records are in: a record that follows an entity is in the entity's, and goes with it when an
        /// entity made in code is added to a file.
        /// </summary>
        private DxfFile _file => Parent != null ? Parent._file : _ownFile;

        /// <summary>
        /// The entity whose record this is, for a record that follows one; null otherwise. The entity's item once it is added to
        /// a file, as the followers of an entity made in code go with it.
        /// </summary>
        internal DxfItem Parent
        {
            get => _extras == null ? null : _extras.Parent;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().Parent = value;
                }
            }
        }

        /// <summary>Which record of <see cref="Parent"/> this is: 1 for the first that follows it; kept as followers are put in or taken out before it.</summary>
        internal int Index
        {
            get => _extras == null ? 0 : _extras.Index;
            set
            {
                if (value != 0 || _extras != null)
                {
                    Extra().Index = value;
                }
            }
        }

        /// <summary>
        /// The items of the records that follow the entity, by the index of the record (none at 0), each made the first time it is
        /// asked for by <see cref="DxfFile.FollowerOf"/>; null until one is.
        /// </summary>
        internal List<DxfItem> Followers
        {
            get => _extras == null ? null : _extras.Followers;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().Followers = value;
                }
            }
        }

        /// <summary>
        /// Gets the type of the entity as the file names it, such as <c>LINE</c>, <c>LWPOLYLINE</c>, <c>HATCH</c> or
        /// <c>INSERT</c>; the type of its new shape once <see cref="Shape"/> is set to one written as another, as a LINE given
        /// a circle is a CIRCLE.
        /// </summary>
        public string Type { get; private set; }

        /// <summary>
        /// Gets the handle of the entity (group 5), as the file writes it in hexadecimal, the spaces around it taken off; null
        /// where it has none, as in a file of R12. A new shape keeps it.
        /// </summary>
        public string Handle
        {
            get
            {
                if (Parent != null)
                {
                    FollowerLook();
                    return _handle;
                }

                if (Volatile.Read(ref _look) == null)
                {
                    // A record written anew since its handle was read (a table's, after each edit) gives it from its first
                    // groups, where reading its look walks every group of it, which is megabytes in a table of a few hundred rows.
                    if (_handle != null)
                    {
                        return _file.HandleOf(this);
                    }

                    ReadLook();
                }

                return _handle;
            }
        }

        /// <summary>The handle as <see cref="Handle"/> gives it, without the look being read where it has not been.</summary>
        internal string HandleAlone =>
            Parent == null && Volatile.Read(ref _look) == null ? _file.HandleOf(this) : Handle;

        /// <summary>
        /// Gets or sets the layer of the entity (group 8) as its record writes it, any space around the name and any escape in
        /// it (<c>\U+00E9</c>) kept; null where the record gives none, which the reader takes as layer 0.
        /// </summary>
        /// <value>
        /// Set, the name as it is to be written, letters beyond ASCII in the file's code page, or as their escapes where the
        /// page has them not; null takes the group out. A layer the layer table does not list, letters of either case the same,
        /// is added to it, in the colour 7 with the linetype CONTINUOUS, and the log says so. The vertices and the end of a
        /// POLYLINE, and the end of an INSERT's attributes, are put on it too, as AutoCAD keeps them.
        /// </value>
        /// <exception cref="System.ArgumentException">Thrown when the name set is empty, has a space at either end, or has a
        /// control character or one of &lt; &gt; / " : ; ? * | = ` in it, which AutoCAD does not take in a name.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed.</exception>
        public string Layer
        {
            get => Look.Layer;
            set => _file.SetLayer(this, value);
        }

        /// <summary>Sets the layer of the entity, and of those of its parts that are on the layer it was on.</summary>
        internal void SetLayerOfHead(string value) => _file.SetLayer(this, value, true);

        /// <summary>
        /// Gets or sets the colour of the entity (group 62) as its record writes it: an AutoCAD colour index from 1 to 255, 0
        /// for BYBLOCK and 256 for BYLAYER, below nought for a colour turned off; null where the record gives none, or one that
        /// is not a whole number.
        /// </summary>
        /// <value>Set, from 0 to 256; null takes the group out, which leaves the colour to the layer.</value>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when the colour set is below 0 or above 256.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed.</exception>
        public int? Colour
        {
            get => Look.Colour;
            set => _file.SetColour(this, value);
        }

        /// <summary>
        /// Gets or sets the colour of the entity as red, green and blue (group 420) as its record writes it, 0xRRGGBB, with
        /// whatever the file puts above those 24 bits; null where the record gives none, or one that is not a whole number.
        /// </summary>
        /// <value>Set, from 0 to 0xFFFFFF; null takes the group out.</value>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when the colour set is below 0 or above 0xFFFFFF.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed, or a colour is
        /// set in a file older than R2004 (AC1018), which has no true colours.</exception>
        public int? TrueColour
        {
            get => Look.TrueColour;
            set => _file.SetTrueColour(this, value);
        }

        /// <summary>
        /// Gets or sets the name of the linetype of the entity (group 6) as its record writes it, such as <c>DASHED</c>,
        /// <c>BYLAYER</c> or <c>ByBlock</c>; null where the record gives none, which takes the linetype of the layer.
        /// </summary>
        /// <value>Set, a linetype of the file's linetype table, letters of either case the same, or BYLAYER or BYBLOCK; null
        /// takes the group out.</value>
        /// <exception cref="System.ArgumentException">Thrown when the linetype set is not in the file's linetype table.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed.</exception>
        public string Linetype
        {
            get => Look.Linetype;
            set => _file.SetLinetype(this, value);
        }

        /// <summary>
        /// Gets or sets the lineweight of the entity (group 370) as its record writes it, in hundredths of a millimetre: 25 for
        /// a line 0.25 wide, -1 by layer, -2 by block and -3 the default; null where the record gives none, or one that is not
        /// a whole number.
        /// </summary>
        /// <value>Set, one of AutoCAD's: -3, -2, -1, 0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106,
        /// 120, 140, 158, 200 or 211; null takes the group out.</value>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when the lineweight set is not one of AutoCAD's.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed, or a lineweight is
        /// set in a file older than R2000 (AC1015), which has no lineweights.</exception>
        public int? Lineweight
        {
            get => Look.Lineweight;
            set => _file.SetLineweight(this, value);
        }

        /// <summary>
        /// Gets or sets the thickness of the entity (group 39), how far it stands up along its extrusion; nought where the
        /// record gives none, or one that is not a finite number.
        /// </summary>
        /// <value>Set, a finite number; nought takes the group out.</value>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when the thickness set is not a finite number.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a block or removed, or a thickness
        /// other than nought is set on a type that has none: those that have one are the LINE, POINT, CIRCLE, ARC, LWPOLYLINE,
        /// POLYLINE, TEXT, SOLID and TRACE.</exception>
        public double Thickness
        {
            get => Look.Thickness;
            set => _file.SetThickness(this, value);
        }

        /// <summary>
        /// Gets every group of the entity's record, in the order of the file, after the group 0 that names its type, each
        /// value the text the file prints; read from the file on each call, a new list each time.
        /// </summary>
        /// <remarks>
        /// Of a POLYLINE they run on through its VERTEX records and its SEQEND, and of an INSERT with attributes through its
        /// ATTRIB records and its SEQEND, each opened by its own group 0, as <see cref="DxfShape.Groups"/> has them. A comment
        /// (group 999) is not among them, though the file keeps it.
        /// </remarks>
        public IReadOnlyList<DxfTypedValue> Groups => _file.GroupsOf(this);

        /// <summary>
        /// The groups for a reader of the subclasses, the reactors left out where they are kept apart from the record
        /// (<see cref="DxfFile.SubclassGroupsOf"/>).
        /// </summary>
        internal IReadOnlyList<DxfTypedValue> SubclassGroups => _file.SubclassGroupsOf(this);

        /// <summary>
        /// Gets the library's shapes for the entity, read from the file the first time they are asked for and kept: what
        /// <see cref="DxfReader"/> reads of it with its default options, in the coordinates of the file, the entity's own where
        /// it is in a block; for an INSERT, its <see cref="DxfInsert"/>.
        /// </summary>
        /// <remarks>
        /// Nearly every entity read is one shape. The reader reads two of a 3DFACE whose four corners are not in one plane,
        /// the triangles it is cut into, and of a polyface mesh of fewer than the four faces a body needs, each face; none of
        /// a type it does not read, such as HATCH, DIMENSION or ATTRIB, nor of an entity with no shape to it, such as a LINE of
        /// no length. An entity of paper space is read as one of model space is. Asked for from several threads at once, the
        /// shapes are read once all the same, or read twice and one reading kept: every thread gets the same list. Once the
        /// entity is changed, they are read again from its new record.
        /// </remarks>
        public IReadOnlyList<object> Shapes
        {
            get
            {
                while (true)
                {
                    object kept = ShapesKept();

                    // A record that follows an entity can be written through the entity as well: read each time, not kept.
                    if (Parent != null)
                    {
                        return IsList(kept) ? (IReadOnlyList<object>)kept : new OneShape(kept);
                    }

                    if (IsList(kept))
                    {
                        return (IReadOnlyList<object>)kept;
                    }

                    // The one shape kept bare is given the list that holds it, kept in its place so that every call gets the same.
                    var list = new OneShape(kept);

                    if (Interlocked.CompareExchange(ref _shapes, list, kept) == kept)
                    {
                        return list;
                    }
                }
            }
        }

        /// <summary>
        /// The shapes as the item keeps them: the one shape itself where there is one and the list of <see cref="Shapes"/> has not
        /// been asked for, else the list; read from the file the first time, and read again when it is not kept (a record that
        /// follows an entity).
        /// </summary>
        private object ShapesKept()
        {
            if (Parent != null)
            {
                return ReadShapes();
            }

            object kept = Volatile.Read(ref _shapes);

            if (kept == null)
            {
                Interlocked.CompareExchange(ref _shapes, ReadShapes(), null);
                kept = Volatile.Read(ref _shapes);
            }

            return kept;
        }

        /// <summary>Whether what the item keeps of its shapes is a list: the two kinds it makes, and not a shape, which is no read-only collection of its own.</summary>
        private static bool IsList(object kept) => kept is ReadOnlyCollection<object> || kept is OneShape;

        /// <summary>
        /// The shapes of the entity for a drawing to walk without making a list of them: the list where it keeps one, else null
        /// and <paramref name="one"/> its one shape, which a build of a million entities asked for each, making 24 bytes of
        /// list and 48 of enumerator for it.
        /// </summary>
        internal IReadOnlyList<object> ShapesOrOne(out object one)
        {
            object kept = ShapesKept();

            if (IsList(kept))
            {
                one = null;
                return (IReadOnlyList<object>)kept;
            }

            one = kept;
            return null;
        }

        /// <summary>The shapes read from the record now: a LINE, ARC, CIRCLE or LWPOLYLINE read from its bytes, the shape itself as the item keeps it; any other the reader's, as <see cref="Listed"/> keeps them.</summary>
        private object ReadShapes()
        {
            if (Type == "INSERT")
            {
                return Listed(_file.ShapesOf(this));
            }

            return _file.TryFastShape(this, out object shape) ? shape : Listed(_file.ShapesReadLong(this));
        }

        /// <summary>
        /// Gets or sets the one shape of the entity: the shape of <see cref="Shapes"/> where it has one, the same object each
        /// time; null where it has none or more than one.
        /// </summary>
        /// <value>
        /// <para>
        /// Set, the shape the entity is written from anew, by the overload of <see cref="DxfWriter"/>'s Add for it: a LINE given
        /// a <see cref="Geometry.GeoLine3"/> from (0, 0, 0) to (100, 0, 0) is that segment, its handle, owner, layer, look,
        /// reactors, extension dictionary and extended data kept as they were and in their order, and every group the reader
        /// does not take for its geometry kept with them. A shape written as another type changes the type, the handle staying:
        /// a LINE given a <see cref="Geometry.GeoCircle3"/> is a CIRCLE, and what the old type alone has, such as the style of a
        /// TEXT, is left out. A TEXT or an MTEXT takes a <see cref="DxfText"/>. The thickness is kept where the new type has one;
        /// the widths of a polyline are not kept. The shape is written as the file's version holds it: in a file of R12, a
        /// chain or loop of the plane as a POLYLINE with its VERTEX records, read back exactly as the lightweight polyline is,
        /// and no subclass markers. The extents of the header grow to hold it.
        /// </para>
        /// <para>
        /// The shape is read back from the new record the next time it is asked for: the segment of the LINE to the bit, the
        /// shapes of the plane as the shapes of space the reader gives.
        /// </para>
        /// </value>
        /// <exception cref="System.ArgumentNullException">Thrown when the shape set is null.</exception>
        /// <exception cref="System.ArgumentException">Thrown when the shape set is not one <see cref="DxfWriter"/> writes without
        /// a tolerance, is written as more than one entity (a face with holes, a body, a box), or as a type the file's version
        /// cannot hold and has no exact form of its own for: a SPLINE, ELLIPSE, MTEXT, RAY or XLINE in a file of R12.</exception>
        /// <exception cref="System.InvalidOperationException">Thrown when the entity is of a type that has no shape of the
        /// library's to set (HATCH, DIMENSION, INSERT and the other types the reader does not read, and a LEADER or a
        /// MULTILEADER, which it reads as its lines), of a block, or removed. A LEADER or a MULTILEADER given null changes
        /// nothing, as before the reader read them.</exception>
        public object Shape
        {
            get
            {
                object kept = ShapesKept();

                if (!IsList(kept))
                {
                    return kept;
                }

                var shapes = (IReadOnlyList<object>)kept;
                return shapes.Count == 1 ? shapes[0] : null;
            }
            set => _file.SetShape(this, value);
        }

        /// <summary>The shapes read as the item keeps them: the shared empty list for none, the shape itself for one, which most entities have, a read-only list for more.</summary>
        private static object Listed(List<object> read) =>
            read.Count == 0 ? NoShapes
            : read.Count == 1 ? read[0]
            : read.AsReadOnly();

        /// <summary>The index of the entity's first record in the file; -1 for an entity added, whose records are its own.</summary>
        internal int First => _first;

        /// <summary>How many records the entity is made of: one, or a POLYLINE's or an INSERT's with those following it.</summary>
        internal int Count => Volatile.Read(ref _countAndFlags) & CountMask;

        /// <summary>The name of the block the entity is in; null for an entity of the drawing.</summary>
        internal string Block
        {
            get => _block;
            set => _block = value;
        }

        /// <summary>The file the entity is of.</summary>
        internal DxfFile File => _file;

        /// <summary>The list of pieces the records of an entity added are in, to be taken out of when it is removed; null for one as the file was read.</summary>
        internal List<DxfFile.Piece> Home
        {
            get => _extras == null ? null : _extras.Home;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().Home = value;
                }
            }
        }

        /// <summary>
        /// The object of the editing model that stands for the record, a <see cref="DxfEntity"/> or a table's record, made the
        /// first time it is asked for: one object for one record, whichever thread asks first.
        /// </summary>
        internal object Wrapper => Volatile.Read(ref _wrapper);

        /// <summary>Keeps the object that stands for the record, where none is kept yet; the one kept either way.</summary>
        internal object KeepWrapper(object wrapper) =>
            Interlocked.CompareExchange(ref _wrapper, wrapper, null) ?? wrapper;

        /// <summary>Makes another object stand for the record, as a converted polyline takes the place of the one it was made from.</summary>
        internal void ReplaceWrapper(object wrapper) => Volatile.Write(ref _wrapper, wrapper);

        /// <summary>
        /// The extended data records of the entity are to be given at their next writing, each by the index of its record (0
        /// the entity's own) and that record's type, as an entity moved has the world points of its extended data, and of its
        /// vertices' and attributes', moved in the same writing of its records; null where there is none to give.
        /// </summary>
        internal List<PendingData> PendingRecords
        {
            get => _extras == null ? null : _extras.PendingRecords;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().PendingRecords = value;
                }
            }
        }

        /// <summary>Whether the entity is being moved with the records that follow it, whose extended data it moves itself: a record that follows it, moved by it, moves none of its own.</summary>
        internal bool CarryingFollowers
        {
            get => _extras == null ? false : _extras.CarryingFollowers;
            set
            {
                if (value || _extras != null)
                {
                    Extra().CarryingFollowers = value;
                }
            }
        }

        /// <summary>
        /// The block of the drawing a copy of an INSERT in no file was copied from, which it places whatever it is renamed: its
        /// name is read as the block's; null for any other item, and once the copy's name is set.
        /// </summary>
        internal DxfFileBlock OriginBlock
        {
            get => _extras == null ? null : _extras.OriginBlock;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().OriginBlock = value;
                }
            }
        }

        /// <summary>
        /// What a copy in no file of an INSERT of a dynamic block carries of the values its original is set to, until the copy
        /// is added to a drawing; null for any other item.
        /// </summary>
        internal DxfBlockReference.HeldEntry CopiedRepresentation
        {
            get => _extras == null ? null : _extras.CopiedRepresentation;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().CopiedRepresentation = value;
                }
            }
        }

        /// <summary>
        /// The INSERT a piece in no file of an exploded reference was made of, one that opens with an extension dictionary,
        /// whose clip the piece is given once it is added to a drawing; null for any other item.
        /// </summary>
        internal DxfBlockReference ClippedAs
        {
            get => _extras?.ClippedAs;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().ClippedAs = value;
                }
            }
        }

        /// <summary>The history a copy in no file of a 3DSOLID carries of its original, until it is added to a drawing; null for none.</summary>
        internal DxfSolidHistory CopiedHistory
        {
            get => _extras?.CopiedHistory;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().CopiedHistory = value;
                }
            }
        }

        /// <summary>Of a copy of a table that shows its title over its style (<see cref="DxfFile.ShowsTitle"/>).</summary>
        internal bool ShowsTitle
        {
            get => _extras != null && _extras.ShowsTitle;
            set
            {
                if (value || _extras != null)
                {
                    Extra().ShowsTitle = value;
                }
            }
        }

        /// <summary>
        /// The contexts of the scales a copy in no file carries of its original, each the name of its entry and a copy of its
        /// record held in no file, in the order of the original's dictionary, until the copy is added to a drawing; null for an
        /// item that carries none.
        /// </summary>
        internal List<KeyValuePair<string, DxfItem>> CopiedContexts
        {
            get => _extras == null ? null : _extras.CopiedContexts;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().CopiedContexts = value;
                }
            }
        }

        /// <summary>
        /// The handle of the IMAGEDEF of the drawing a copy of an IMAGE in no file is to go into, which
        /// <c>DxfRasterImage.AssociateRasterDef</c> gave it: kept as the copy is written there, where a pointer of the copy
        /// would be taken for one of the drawing it was copied from; null for any other item. Only
        /// <c>DxfBlockTableRecord.AppendEntity</c> brings such a copy in: the copies <c>DxfDatabase.Insert</c> and
        /// <c>WblockCloneObjects</c> make, and those of the entities of a block copied, are the library's own and given none.
        /// </summary>
        internal string KeptImageDef
        {
            get => _extras == null ? null : _extras.KeptImageDef;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().KeptImageDef = value;
                }
            }
        }

        /// <summary>
        /// Whether a copy in no file of an ATTDEF was placed in model space or paper space, where it is fitted by its tag, or
        /// in a block, where by its value; null for any other item.
        /// </summary>
        internal bool? PlacedInSpace
        {
            get => _extras == null ? null : _extras.PlacedInSpace;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().PlacedInSpace = value;
                }
            }
        }

        /// <summary>The records the entity's own, once it is changed or added; null for an entity as the file was read.</summary>
        internal DxfFile.Piece Piece
        {
            get => _extras == null ? null : _extras.Piece;
            set
            {
                if (value != null || _extras != null)
                {
                    Extra().Piece = value;
                }
            }
        }

        /// <summary>
        /// The record of the file an entity brought back by <see cref="DxfDatabase.UneraseObjects(IEnumerable{DxfEntity})"/> was read from, whose place it
        /// was written in again; -1 for any other.
        /// </summary>
        internal int OriginSlot
        {
            get => _extras == null || _extras.OriginPlusOne == 0 ? -1 : _extras.OriginPlusOne - 1;
            set => Extra().OriginPlusOne = value + 1;
        }

        /// <summary>The number <see cref="DxfSpace.Append"/> gave an entity added, the first 1; kept by the item it is brought back as.</summary>
        internal int Added
        {
            get => _extras == null ? 0 : _extras.Added;
            set => Extra().Added = value;
        }

        /// <summary>
        /// Where the entity stands among all its space ever held, the erased ones with them, which an erasure does not change:
        /// the record of the file it was read from, and after those the entities added, in the order they were added.
        /// </summary>
        internal long Order =>
            _first >= 0 ? _first
            : OriginSlot >= 0 ? OriginSlot
            : (long)int.MaxValue + Added;

        /// <summary>The space of the drawing the entity is in, to be removed from; null for one of paper space or a block.</summary>
        internal DxfSpace Space { get; set; }

        /// <summary>Whether the entity is in paper space.</summary>
        internal bool IsPaper
        {
            get => Has(PaperFlag);
            set => SetFlag(PaperFlag, value);
        }

        /// <summary>Whether the entity has been removed from its space; a record that follows one, with it.</summary>
        internal bool IsRemoved
        {
            get => Has(RemovedFlag) || (Parent != null && Parent.IsRemoved);
            set => SetFlag(RemovedFlag, value);
        }

        /// <summary>
        /// Whether the record was walked for a width and none was found, as <see cref="DxfFile.HasWidthOf"/> reads it: kept so
        /// that a REGEN of a drawing of 200 000 polylines does not walk each of them again to be told so (a tenth of it). Only
        /// the answer no is kept, as the many polylines have none, the one bit left of the word of the count; a polyline with a
        /// width is walked each time. Forgotten when the record is written anew.
        /// </summary>
        internal bool KnownWithoutWidth
        {
            get => Has(NoWidthFlag);
            set => SetFlag(NoWidthFlag, value);
        }

        /// <summary>The entity's record has been written anew: its type is that of the new record, and its look, width and shapes are read again.</summary>
        internal void Changed(string type)
        {
            Type = type;
            Volatile.Write(ref _look, null);
            Volatile.Write(ref _shapes, null);
            SetFlag(NoWidthFlag, false);
        }

        private DxfFile.Look Look
        {
            get
            {
                DxfFile.Look look = Volatile.Read(ref _look);

                if (Parent != null)
                {
                    return FollowerLook();
                }

                return look ?? ReadLook();
            }
        }

        /// <summary>
        /// The look of a record that follows an entity, its handle left in <see cref="_handle"/>: kept while the record is the
        /// same bytes, as every writing gives a record new ones, where 30 000 reads of an attribute's handle each walked its
        /// record.
        /// </summary>
        private DxfFile.Look FollowerLook()
        {
            DxfFile.Rec record = _file.RecordAt(this, 0);
            Extras extras = Extra();
            DxfFile.Look look = Volatile.Read(ref _look);

            if (
                look == null
                || !ReferenceEquals(Volatile.Read(ref extras.ReadBytes), record.Bytes)
                || extras.ReadStart != record.Start
            )
            {
                look = _file.LookOf(this, out string handle, out _);
                _handle = handle;
                Volatile.Write(ref _look, look);
                extras.ReadStart = record.Start;
                Volatile.Write(ref extras.ReadBytes, record.Bytes);
            }

            return look;
        }

        /// <summary>
        /// Reads the look and the handle from the record and keeps them, the look as the file shares it with the entities of the
        /// same look, the handle written first so that whoever sees the look sees it; the look kept, whichever thread read first.
        /// </summary>
        private DxfFile.Look ReadLook(bool display = false)
        {
            DxfFile.Look look = _file.LookOf(
                this,
                out string handle,
                out bool hidden,
                display,
                out bool noWidth,
                out bool transparent
            );
            _handle = handle;
            SetFlag(HiddenFlag, hidden);
            SetFlag(TransparencyFlag, transparent);

            if (noWidth)
            {
                SetFlag(NoWidthFlag, true);
            }

            return Interlocked.CompareExchange(ref _look, look, null) ?? look;
        }

        /// <summary>
        /// The handle, as <see cref="Handle"/> gives it, for a drawing that is about to draw the entity: where the look is not
        /// read yet it is read in the walk that also settles what the drawing asks of the same record, a polyline's width.
        /// </summary>
        internal string HandleForDisplay
        {
            get
            {
                if (Parent == null && Volatile.Read(ref _look) == null)
                {
                    ReadLook(true);
                    return _handle;
                }

                return Handle;
            }
        }

        /// <summary>
        /// Whether the entity is hidden, as <see cref="DxfFile.IsHidden"/> reads its record: found with the look, in the same
        /// walk over the record, and kept as the look is, to be read again when the record is written anew.
        /// </summary>
        internal bool IsHidden
        {
            get
            {
                if (Parent != null)
                {
                    return _file.IsHidden(this);
                }

                if (Volatile.Read(ref _look) == null)
                {
                    ReadLook();
                }

                return Has(HiddenFlag);
            }
        }

        /// <summary>
        /// Whether the record may hold a transparency, a group 440 in the part all entities have: where it says no,
        /// <see cref="DxfEntity.Transparency"/> is ByLayer with nothing read, which a drawing asks of every entity it draws.
        /// Found with the look, as <see cref="IsHidden"/> is; a record that follows an entity keeps none and says yes.
        /// </summary>
        internal bool MayHoldTransparency
        {
            get
            {
                if (Parent != null)
                {
                    return true;
                }

                if (Volatile.Read(ref _look) == null)
                {
                    ReadLook();
                }

                return Has(TransparencyFlag);
            }
        }

        /// <summary>The state few entities have, made when one is first set.</summary>
        private Extras Extra() =>
            Volatile.Read(ref _extras) ?? Interlocked.CompareExchange(ref _extras, new Extras(), null) ?? _extras;

        /// <summary>
        /// Gives the entity as a line for debugging: its type, its handle and its layer.
        /// </summary>
        /// <returns>The entity as a line, such as <c>LINE 2F on steel</c>.</returns>
        public override string ToString() =>
            Type + (Handle != null ? " " + Handle : string.Empty) + " on " + (Layer ?? "0");

        /// <summary>
        /// What few entities have, kept apart so that the many which have none do not carry it: a million entities of a drawing
        /// as it was read hold one reference to it each, where its ten fields took 80 bytes of every one.
        /// </summary>
        private sealed class Extras
        {
            internal DxfItem Parent;
            internal int Index;
            internal List<DxfItem> Followers;

            // The bytes and place of the record the look and handle of a follower were read of.
            internal byte[] ReadBytes;
            internal int ReadStart;
            internal List<DxfFile.Piece> Home;
            internal List<PendingData> PendingRecords;
            internal bool CarryingFollowers;
            internal DxfFileBlock OriginBlock;
            internal List<KeyValuePair<string, DxfItem>> CopiedContexts;
            internal DxfSolidHistory CopiedHistory;
            internal bool ShowsTitle;
            internal DxfBlockReference.HeldEntry CopiedRepresentation;
            internal DxfBlockReference ClippedAs;
            internal string KeptImageDef;
            internal bool? PlacedInSpace;
            internal DxfFile.Piece Piece;
            internal int Added;
            internal int OriginPlusOne;
        }

        /// <summary>
        /// The one shape of an entity as a read-only list: 24 bytes, where a list of one in a read-only wrapper takes 88, which
        /// a million entities of one shape each keep.
        /// </summary>
        private sealed class OneShape : IReadOnlyList<object>
        {
            private readonly object _shape;

            internal OneShape(object shape)
            {
                _shape = shape;
            }

            public int Count => 1;

            public object this[int index]
            {
                get
                {
                    if (index != 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(index));
                    }

                    return _shape;
                }
            }

            public IEnumerator<object> GetEnumerator()
            {
                yield return _shape;
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        /// <summary>Extended data a record of an entity is to be given: the index of the record, its type, and the groups.</summary>
        internal sealed class PendingData
        {
            internal PendingData(int index, string type, IReadOnlyList<DxfTypedValue> groups)
            {
                Index = index;
                Type = type;
                Groups = groups;
            }

            internal int Index { get; }

            internal string Type { get; }

            internal IReadOnlyList<DxfTypedValue> Groups { get; }
        }
    }
}
