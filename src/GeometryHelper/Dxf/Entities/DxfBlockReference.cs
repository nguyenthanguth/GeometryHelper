using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An INSERT of a DXF file, as AutoCAD's <c>BlockReference</c>: a block placed at <see cref="Position"/>, turned by
    /// <see cref="Rotation"/> and scaled by <see cref="ScaleFactors"/> in the plane of its <see cref="Normal"/>, with the
    /// values of its attributes in <see cref="AttributeCollection"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The INSERT of the block BOLT at (0, -60, 0), turned by nought and scaled by 1, whose block's origin is (5, 5, 0), has the
    /// <see cref="BlockTransform"/> that moves by (-5, -65, 0): a point of the block at its origin lands on the insertion
    /// point. <see cref="Name"/> is the name of the block it places, BOLT; <see cref="DxfEntity.BlockName"/> is that of the
    /// block it is in, <c>*Model_Space</c>, as AutoCAD names them.
    /// </para>
    /// <para>
    /// Its points are in world coordinates, as AutoCAD gives them, though the file writes the insertion point in the system of
    /// the normal's plane. Moved, turned, scaled or given a new normal, by a setter or by
    /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/>, an INSERT carries its ATTRIBs with it, each by the same change of placement,
    /// their values untouched. <see cref="DxfEntity.GetGeometry"/> gives the shapes of its block placed as
    /// <see cref="DxfReader"/> places them; <see cref="Explode"/> gives its block's entities placed, in no file.
    /// </para>
    /// <para>
    /// <c>new DxfBlockReference(new GeoPoint3(10, 20, 0), db.BlockTable["BOLT"])</c> makes one in code, to be added by
    /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> to a block of the same drawing; a block that would come to
    /// insert itself is refused. A copy of an INSERT, <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/>'s, added to
    /// another drawing places the block of its name there, whatever that drawing's block of the name holds, as AutoCAD binds
    /// a block by its name; where that drawing has no block of the name, it brings a copy of its own block, under its name,
    /// with the blocks that block inserts that the drawing has not, as AutoCAD's <c>WblockCloneObjects</c> brings them.
    /// </para>
    /// <para>
    /// <see cref="DxfEntity.GetGeometry"/> places the block anew on each call, a new list each time; where what it would place
    /// passes <see cref="DxfReadOptions.MaxPlacedEntities"/> it places nothing, and gives no shapes.
    /// </para>
    /// </remarks>
    public class DxfBlockReference : DxfEntity
    {
        // Set while the INSERT is moved out of one EXPLODE takes apart (ExplodeBy), the second where its ATTRIBs are then moved
        // as texts exploded.
        private bool _exploding;
        private bool _readableAttributes;

        // The groups of AcDbBlockReference (and AcDbMInsertBlock) in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[] { 100, 66, 2, 10, 20, 30, 41, 42, 43, 50, 70, 71, 44, 45, 210, 220, 230 }
        );

        // The types whose thickness a placed shape's is written to.
        private static readonly HashSet<string> Thick = new HashSet<string>(StringComparer.Ordinal)
        {
            "LINE",
            "POINT",
            "CIRCLE",
            "ARC",
            "LWPOLYLINE",
            "POLYLINE",
            "TEXT",
            "SOLID",
            "TRACE",
        };

        private static readonly GeoPoint3 Origin = new GeoPoint3(0.0, 0.0, 0.0);

        // The record of a context of an INSERT of an annotative block, as AutoCAD 2021 writes it, and its groups the library
        // reads and writes, in their slots: the angle in degrees (50), the insertion point (10, 20, 30) and the scale factors
        // (41, 42, 43) (check D35b).
        internal const string ContextType = "ACDB_BLKREFOBJECTCONTEXTDATA_CLASS";
        private static readonly int[] ContextCodes = { 50, 10, 20, 30, 41, 42, 43 };
        private const int AtDegrees = 0;
        private const int AtX = 1;
        private const int AtY = 2;
        private const int AtZ = 3;
        private const int ScaledX = 4;
        private const int ScaledY = 5;
        private const int ScaledZ = 6;

        private DxfBlockTableRecord _record;
        private DxfAttributeCollection _collection;

        // The contexts of the INSERT and the groups of its shown one as last read, kept until the records of its file next
        // change (Shown).
        private Tuple<DxfItem, int, ShownContexts, ContextGroups> _contexts;

        /// <summary>
        /// Initializes an INSERT of a block at a point, as AutoCAD's <c>new BlockReference(position, blockTableRecord)</c>: not
        /// turned, scaled by 1, on layer 0, in no file until it is added to a block of the drawing the block is of.
        /// </summary>
        /// <param name="position">The insertion point, in world coordinates.</param>
        /// <param name="blockTableRecord">The block it places, of a drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the block is null.</exception>
        /// <exception cref="ArgumentException">Thrown when a coordinate is not a finite number, or the block is a layout.</exception>
        public DxfBlockReference(GeoPoint3 position, DxfBlockTableRecord blockTableRecord)
            : this("AcDbBlockReference", position, blockTableRecord, null) { }

        /// <summary>The object of a record of a file.</summary>
        private protected DxfBlockReference(DxfItem item)
            : base(item) { }

        /// <summary>An INSERT made in code under a subclass marker, with the groups of an array after its point where given.</summary>
        private protected DxfBlockReference(
            string marker,
            GeoPoint3 position,
            DxfBlockTableRecord blockTableRecord,
            IEnumerable<DxfTypedValue> array
        )
            : base("INSERT", Groups(marker, position, blockTableRecord, array))
        {
            _record = blockTableRecord;
        }

        /// <summary>
        /// Gets the name of the block the INSERT places (group 2), as AutoCAD's <c>Name</c>: as the block table names it, its
        /// escapes read as letters, such as <c>BOLT</c> or <c>*U1</c>.
        /// </summary>
        public string Name => DxfReader.NameOf(GetString(2) ?? string.Empty);

        /// <summary>
        /// Gets or sets the block the INSERT places, as AutoCAD's <c>BlockTableRecord</c> gives its id: the record of the block
        /// table named by <see cref="Name"/>; null where the drawing has no block of that name. A copy in no file yet, as
        /// <see cref="Explode"/> gives a nested INSERT, places the block of the drawing it was copied from, as AutoCAD's copy
        /// keeps its block's id, until it is added to a drawing: a copy in no file gives the block of the drawing it was copied
        /// from while that block is there, renamed or not.
        /// </summary>
        /// <value>Set, a block of the same drawing, written as its name; the attributes are kept as they are.</value>
        /// <exception cref="ArgumentNullException">Thrown when the block set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the block set is in no file or another, is a layout, is erased, or would
        /// make the block the INSERT is in insert itself.</exception>
        public DxfBlockTableRecord BlockTableRecord
        {
            get
            {
                string name = Name;

                if (_record != null && string.Equals(_record.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return _record;
                }

                return Item.File.BlockSource(Item) is DxfFile source ? Resolve(source, name) : null;
            }
            set
            {
                DxfBlockTableRecord now = BlockTableRecord;

                // The block it places already, or none where the drawing has none of its name: nothing to check or write.
                if (
                    ReferenceEquals(value, now)
                    && (value == null || string.Equals(value.Name, Name, StringComparison.Ordinal))
                )
                {
                    return;
                }

                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                CheckBlock(value, nameof(value));

                if (IsResident)
                {
                    if (value.File != Item.File)
                    {
                        throw new ArgumentException(
                            "The block " + value.Name + " is of another drawing than the INSERT.",
                            nameof(value)
                        );
                    }

                    DxfBlockTableRecord owner = Owner as DxfBlockTableRecord;

                    if (owner != null && !owner.IsLayout && Inserts(value, owner, null, out _))
                    {
                        throw new ArgumentException(
                            "The block " + value.Name + " would make the block " + owner.Name + " insert itself.",
                            nameof(value)
                        );
                    }
                }

                _record = value;

                if (!string.Equals(value.Name, GetString(2), StringComparison.Ordinal))
                {
                    SetString(2, value.Name);
                }
            }
        }

        /// <summary>
        /// Gets or sets where the INSERT puts its block's origin (groups 10, 20, 30), as AutoCAD's <c>Position</c>: in world
        /// coordinates, the file's point taken from the system of the <see cref="Normal"/>'s plane; the origin where the record
        /// gives none. An INSERT of an annotative block stands where its context of the scale 1:1 says, else its default
        /// context, as AutoCAD 2021 reads one whatever CANNOSCALE says, and as <see cref="DxfDBText.Position"/> reads a text: the
        /// INSERT of Valve - Metric of AutoCAD's sample, its record at (13.883, 279.776) unturned and unscaled, its context of
        /// 1:1 at (113.883, 279.776) turned 45 degrees and scaled by 2, stands there, turned and scaled so (check D35b). Its
        /// <see cref="Rotation"/>, <see cref="ScaleFactors"/> and so <see cref="BlockTransform"/> are that context's too.
        /// </summary>
        /// <value>Set, the point the INSERT is moved to, its ATTRIBs moved with it; an annotative one's written into the context
        /// it is read at, and into its record where that context is the default, whose data the record holds, as AutoCAD 2021
        /// writes it. So for its <see cref="Rotation"/>.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        public GeoPoint3 Position
        {
            get
            {
                GeoPoint3 own = GetPoint(10, Origin);
                bool held = Shown(out ContextGroups shown) != null && shown.Has(AtX) && shown.Has(AtY);
                return OcsToWorld(
                    Normal,
                    held ? new GeoPoint3(shown.Value(AtX, 0.0), shown.Value(AtY, 0.0), shown.Value(AtZ, own.Z)) : own
                );
            }
            set
            {
                CheckPoint(value);

                if (!SamePoint(value, Position))
                {
                    GeoPoint3 point = WorldToOcs(Normal, value);
                    ShownContexts contexts = Shown(out ContextGroups shown);

                    if (contexts == null)
                    {
                        Place(PointGroups(10, point, Origin));
                        return;
                    }

                    Place(
                        contexts.ShownIsDefault ? PointGroups(10, point, Origin) : new KeyValuePair<int, string>[0],
                        () =>
                        {
                            shown.Write(AtX, point.X, AtY, point.Y);
                            shown.Write(AtZ, point.Z);
                        }
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets how far the INSERT turns its block (group 50, in degrees), as AutoCAD's <c>Rotation</c>: in radians,
        /// counter-clockwise about its normal; nought where the record gives none. An annotative one's is that of the context it
        /// is read at, as <see cref="Position"/> says.
        /// </summary>
        /// <value>Set, the angle the INSERT is turned to about its insertion point, its ATTRIBs turned with it; an annotative
        /// one's written as <see cref="Position"/> writes it.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the angle set is not a finite number.</exception>
        public double Rotation
        {
            get
            {
                bool held = Shown(out ContextGroups shown) != null && shown.Has(AtDegrees);
                return (held ? shown.Value(AtDegrees, 0.0) : GetDouble(50, 0.0)) * (Math.PI / 180.0);
            }
            set
            {
                Guard.Finite(value, nameof(value), "An angle has to be a finite number.");

                if (!Same(value, Rotation))
                {
                    var angle = new KeyValuePair<int, string>(50, Numbers.Exact(DxfOcsTransform.Degrees(value)));
                    ShownContexts contexts = Shown(out ContextGroups shown);

                    if (contexts == null)
                    {
                        Place(angle);
                        return;
                    }

                    Place(contexts.ShownIsDefault ? new[] { angle } : new KeyValuePair<int, string>[0], () =>
                        shown.Write(AtDegrees, DxfOcsTransform.Degrees(value))
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets how the INSERT scales its block along its x, y and z (groups 41, 42, 43), as AutoCAD's
        /// <c>ScaleFactors</c>; 1 for each the record gives none of. A factor below nought mirrors the block. An annotative
        /// one's are those of the context it is read at, as <see cref="Position"/> says.
        /// </summary>
        /// <value>Set, three finite factors none of them nought, its ATTRIBs scaled with it. An annotative one's are written
        /// into every context, each the factors given times the scale of the context read over its own, and into its record so
        /// for its default, as AutoCAD 2021 writes them: 3 set at 1:1 is 3 in the context of 1:1 and 6 in that of 1:2.</value>
        /// <exception cref="ArgumentException">Thrown when a factor set is nought or not a finite number.</exception>
        public GeoVector3 ScaleFactors
        {
            get
            {
                GeoVector3 own = OwnScale();

                if (Shown(out ContextGroups shown) == null)
                {
                    return own;
                }

                return new GeoVector3(
                    shown.Value(ScaledX, own.X),
                    shown.Value(ScaledY, own.Y),
                    shown.Value(ScaledZ, own.Z)
                );
            }
            set
            {
                GeoVector3 now = ScaleFactors;

                if (Same(value.X, now.X) && Same(value.Y, now.Y) && Same(value.Z, now.Z))
                {
                    return;
                }

                if (!value.IsValid || value.X == 0.0 || value.Y == 0.0 || value.Z == 0.0)
                {
                    throw new ArgumentException(
                        "Scale factors have to be finite numbers, none of them nought: " + value + " is not.",
                        nameof(value)
                    );
                }

                ShownContexts contexts = Shown(out _);

                if (contexts == null)
                {
                    Place(Join(Factor(41, value.X, now.X), Factor(42, value.Y, now.Y), Factor(43, value.Z, now.Z)));
                    return;
                }

                GeoVector3 own = OwnScale();
                double toDefault = contexts.ShownRatio / contexts.DefaultRatio;
                Place(
                    Join(
                        Factor(41, value.X * toDefault, own.X),
                        Factor(42, value.Y * toDefault, own.Y),
                        Factor(43, value.Z * toDefault, own.Z)
                    ),
                    () =>
                    {
                        for (int i = 0; i < contexts.All.Count; i++)
                        {
                            double k = contexts.ShownRatio / contexts.Ratios[i];
                            ContextGroups context = ContextGroups.Read(contexts.All[i], ContextCodes);
                            context.Write(ScaledX, value.X * k, ScaledY, value.Y * k);
                            context.Write(ScaledZ, value.Z * k);
                        }
                    }
                );
            }
        }

        /// <summary>
        /// Gives a copy that carries contexts, added to a drawing that holds no list of scales, the point, angle and scale factors
        /// it is read at, as AutoCAD 2021's copy reads (check D35b), its contexts and its ATTRIBs' left behind, its ATTRIBs read
        /// at their records.
        /// </summary>
        private protected override void LeaveContexts()
        {
            if (Shown(out _) == null)
            {
                base.LeaveContexts();
                return;
            }

            GeoVector3 scale = ScaleFactors;
            double degrees = Rotation * (180.0 / Math.PI);
            GeoPoint3 position = Position;
            base.LeaveContexts();
            _contexts = null;
            GeoVector3 own = OwnScale();
            SetGroups(
                Join(
                    PointGroups(10, WorldToOcs(Normal, position), Origin),
                    Factor(41, scale.X, own.X),
                    Factor(42, scale.Y, own.Y),
                    Factor(43, scale.Z, own.Z),
                    Same(degrees, GetDouble(50, 0.0))
                        ? new KeyValuePair<int, string>[0]
                        : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(degrees + 0.0)) }
                )
            );
        }

        /// <summary>The scale factors as the record gives them, as <see cref="ScaleFactors"/> reads those of an INSERT of no contexts.</summary>
        private GeoVector3 OwnScale() => new GeoVector3(GetDouble(41, 1.0), GetDouble(42, 1.0), GetDouble(43, 1.0));

        /// <summary>
        /// Gives an INSERT of an annotative block that holds no context the scale as its one context, the default, and its record
        /// and that context the factors it has divided by the scale, as AutoCAD 2021 gave an INSERT the scale 1:50 (50 for 1);
        /// its attributes get a context of the scale as well, and are not moved otherwise.
        /// </summary>
        internal void AddFirstContext(DxfAnnotationScale scale)
        {
            GeoVector3 own = OwnScale();
            double ratio = scale.Scale;
            var factors = new GeoVector3(own.X / ratio, own.Y / ratio, own.Z / ratio);
            WriteFirstReferenceContext(Item, scale, factors);
            SetGroups(
                Factor(41, factors.X, own.X)
                    .Concat(Factor(42, factors.Y, own.Y))
                    .Concat(Factor(43, factors.Z, own.Z))
                    .ToArray()
            );
            AddToAttributes(
                Item,
                scale,
                1.0 / ratio,
                new GeoPoint3(GetDouble(10, 0.0), GetDouble(20, 0.0), GetDouble(30, 0.0))
            );
        }

        /// <summary>
        /// The contexts of an INSERT of an annotative block, as AutoCAD 2021 reads it (<see cref="Position"/>), and the groups of
        /// the one it is shown at, read once until the records of its file next change; null and null for one of none.
        /// </summary>
        private ShownContexts Shown(out ContextGroups shown)
        {
            DxfItem item = Item;
            int edits = item.File.EditCount;
            Tuple<DxfItem, int, ShownContexts, ContextGroups> kept = Volatile.Read(ref _contexts);

            if (kept != null && ReferenceEquals(kept.Item1, item) && kept.Item2 == edits)
            {
                shown = kept.Item4;
                return kept.Item3;
            }

            ShownContexts contexts = ContextsOfType(ContextType, ContextType);
            shown = contexts == null ? null : ContextGroups.Read(contexts.Shown, ContextCodes);
            Volatile.Write(ref _contexts, Tuple.Create(item, edits, contexts, shown));
            return contexts;
        }

        /// <summary>
        /// Gets or sets the normal of the plane the INSERT turns its block in (groups 210, 220, 230), as AutoCAD's
        /// <c>Normal</c>; of unit length, (0, 0, 1) where the record gives none.
        /// </summary>
        /// <value>Set, a direction of some length, written made of unit length, alone: the insertion point, and every context
        /// of an annotative one, keep their coordinates in the system of the plane, which is the new one's, as AutoCAD 2021
        /// writes it; the ATTRIBs follow the block. An INSERT at (300, 100, 0) turned 0.3, given the normal (0, 0.6, 0.8), stands
        /// at (-300, -80, 60), still turned 0.3 (check D35d); the valve read at (113.883, 279.776, 0) at 1:1 stands at
        /// (-113.883, -223.821, 167.866) (check D35c).</value>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        public GeoVector3 Normal
        {
            get => GetNormal();
            set => Place(NormalGroups(value));
        }

        /// <summary>
        /// Gives the INSERT a normal, its insertion point kept where it stands in the world, written anew in the system of the
        /// new plane, and its ATTRIBs following the block: for the INSERTs the library makes and places itself, as the arrows of
        /// a leader.
        /// </summary>
        internal void SetNormalKeepingPlace(GeoVector3 value)
        {
            KeyValuePair<int, string>[] normal = NormalGroups(value);

            if (normal.Length == 0)
            {
                return;
            }

            double length = value.Length;
            GeoVector3 unit = Math.Abs(length - 1.0) <= 1E-12 ? value : value.Divide(length);
            Place(Join(PointGroups(10, WorldToOcs(unit, Position), Origin), normal));
        }

        /// <summary>
        /// Gets or sets the transformation that places the block, as AutoCAD's <c>BlockTransform</c>: from the coordinates of
        /// the block to the world, the block's origin taken to <see cref="Position"/>, its axes scaled by
        /// <see cref="ScaleFactors"/>, turned by <see cref="Rotation"/> and stood in the plane of <see cref="Normal"/>. The
        /// origin of the block is taken as (0, 0, 0) where the drawing has no block of the INSERT's name.
        /// </summary>
        /// <value>Set, a transformation an INSERT can hold, its axes square to one another: the position, rotation, scale
        /// factors and normal that make it written, the ATTRIBs carried by the change. An annotative one's point, angle and scale
        /// factors are written into the context it is read at, and into its record where that context is the default, its other
        /// contexts left as they are, as AutoCAD 2021 writes them: the valve read at 1:1 beside a default of 1:2 scaled by 3,
        /// given the placing to (50, 300) turned 0.5 and scaled by 3, has its context of 1:1 so and that of 1:2 as it was
        /// (check D35c).</value>
        /// <exception cref="ArgumentNullException">Thrown when the transformation set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation set shears or flattens, which an INSERT does not hold.</exception>
        public GeoTransform3 BlockTransform
        {
            get => PlacedFrom(BlockTableRecord?.Origin ?? Origin);
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                GeoTransform3 now = BlockTransform;
                bool same = true;

                for (int r = 0; r < 4 && same; r++)
                {
                    for (int c = 0; c < 4 && same; c++)
                    {
                        same = Same(value[r, c], now[r, c]);
                    }
                }

                if (same)
                {
                    return;
                }

                // The INSERT that stands unturned at the origin of the world, with no normal of its own, carried by the transformation.
                GeoPoint3 origin = BlockTableRecord?.Origin ?? Origin;
                System(
                    new GeoPoint3(0.0, 0.0, 0.0),
                    new GeoVector3(1.0, 1.0, 1.0),
                    0.0,
                    new GeoVector3(0.0, 0.0, 1.0),
                    value,
                    nameof(value),
                    false,
                    out GeoVector3 scale,
                    out double rotation,
                    out GeoVector3 normal,
                    out _,
                    out _
                );
                GeoPoint3 position = value.Transform(origin);
                GeoVector3 factors = ScaleFactors;
                double degrees = rotation;
                GeoVector3 normalNow = Normal;
                ShownContexts contexts = Shown(out ContextGroups shown);

                if (contexts != null)
                {
                    // An annotative one's placing is written into the context it is shown at, and its record where that is the
                    // default, as its point, angle and scale factors are (check D35c).
                    GeoPoint3 point = WorldToOcs(normal, position);
                    GeoVector3 own = OwnScale();
                    KeyValuePair<int, string>[] turned =
                        Same(normal.X, normalNow.X) && Same(normal.Y, normalNow.Y) && Same(normal.Z, normalNow.Z)
                            ? new KeyValuePair<int, string>[0]
                            : NormalGroups(normal);
                    Place(
                        contexts.ShownIsDefault
                            ? Join(
                                PointGroups(10, point, Origin),
                                Factor(41, scale.X, own.X),
                                Factor(42, scale.Y, own.Y),
                                Factor(43, scale.Z, own.Z),
                                Same(degrees, GetDouble(50, 0.0))
                                    ? new KeyValuePair<int, string>[0]
                                    : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(degrees + 0.0)) },
                                turned
                            )
                            : turned,
                        () =>
                        {
                            shown.Write(AtX, point.X, AtY, point.Y);
                            shown.Write(AtZ, point.Z);
                            shown.Write(AtDegrees, degrees);
                            shown.Write(ScaledX, scale.X, ScaledY, scale.Y);
                            shown.Write(ScaledZ, scale.Z);
                        }
                    );
                    return;
                }

                Place(
                    Join(
                        PointGroups(10, WorldToOcs(normal, position), Origin),
                        Factor(41, scale.X, factors.X),
                        Factor(42, scale.Y, factors.Y),
                        Factor(43, scale.Z, factors.Z),
                        Same(degrees * (Math.PI / 180.0), Rotation)
                            ? new KeyValuePair<int, string>[0]
                            : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(degrees + 0.0)) },
                        Same(normal.X, normalNow.X) && Same(normal.Y, normalNow.Y) && Same(normal.Z, normalNow.Z)
                            ? new KeyValuePair<int, string>[0]
                            : NormalGroups(normal)
                    )
                );
            }
        }

        /// <summary>What a drawing is made of an INSERT from: the block it places, where, and the part of its <see cref="BlockTransform"/> the plane takes.</summary>
        internal struct DisplayRead
        {
            /// <summary>The <see cref="BlockTableRecord"/>; null where the drawing has no block of the INSERT's name.</summary>
            internal DxfBlockTableRecord Block;

            /// <summary>The <see cref="Position"/>.</summary>
            internal GeoPoint3 Position;

            /// <summary>The entries <c>[0, 0]</c>, <c>[1, 0]</c>, <c>[0, 1]</c>, <c>[1, 1]</c>, <c>[0, 3]</c> and <c>[1, 3]</c> of the <see cref="BlockTransform"/>.</summary>
            internal double A,
                B,
                C,
                D,
                Tx,
                Ty;
        }

        /// <summary>
        /// Reads what the display draws an INSERT by, as <see cref="BlockTableRecord"/>, <see cref="Position"/> and
        /// <see cref="BlockTransform"/> give it, to the bit: of an INSERT that has no contexts, from one pass over the groups of
        /// its record, where the three each read the normal, the scale factors and the angle again. False, with nothing read, for
        /// an INSERT whose record holds an extension dictionary (which may hold annotative contexts and a clip), a copy that
        /// carries contexts or a block of its own, one in no drawing, and one given its block by code; those read each property.
        /// A true answer says that the INSERT has no contexts and no clip, so that nothing of either is looked for. Nothing is
        /// kept: the pass is made afresh each time, so that an edit of the INSERT is seen by the next one.
        /// </summary>
        internal bool TryReadForDisplay(out DisplayRead read)
        {
            read = default(DisplayRead);

            if (_record != null || !Item.File.TryInsertGroups(Item, out DxfFile.InsertGroups g))
            {
                return false;
            }

            int have = g.Have;
            GeoVector3 normal = UnitNormal(
                (
                    have
                    & (
                        DxfFile.InsertGroups.HasNormalX
                        | DxfFile.InsertGroups.HasNormalY
                        | DxfFile.InsertGroups.HasNormalZ
                    )
                ) != 0,
                g.NormalX,
                g.NormalY,
                g.NormalZ
            );
            GeoPoint3 point =
                (have & (DxfFile.InsertGroups.HasX | DxfFile.InsertGroups.HasY | DxfFile.InsertGroups.HasZ)) == 0
                    ? Origin
                    : new GeoPoint3(g.X, g.Y, g.Z);
            GeoPoint3 at = OcsToWorld(normal, point);
            read.Position = at;
            read.Block = Resolve(Item.File, DxfReader.NameOf(g.Name ?? string.Empty));

            if (read.Block == null)
            {
                return true;
            }

            GeoPoint3 origin = read.Block.Origin;
            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            double sx = (have & DxfFile.InsertGroups.HasScaleX) != 0 ? g.ScaleX : 1.0;
            double sy = (have & DxfFile.InsertGroups.HasScaleY) != 0 ? g.ScaleY : 1.0;
            double sz = (have & DxfFile.InsertGroups.HasScaleZ) != 0 ? g.ScaleZ : 1.0;
            double angle = ((have & DxfFile.InsertGroups.HasDegrees) != 0 ? g.Degrees : 0.0) * (Math.PI / 180.0);
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            GeoVector3 x = u.Multiply(cos).Add(v.Multiply(sin)).Multiply(sx);
            GeoVector3 y = v.Multiply(cos).Subtract(u.Multiply(sin)).Multiply(sy);
            GeoVector3 z = normal.Multiply(sz);

            // The origin of the block taken through the axes, as Transform of a vector takes it.
            double shiftX = x.X * origin.X + y.X * origin.Y + z.X * origin.Z;
            double shiftY = x.Y * origin.X + y.Y * origin.Y + z.Y * origin.Z;
            read.A = x.X;
            read.B = x.Y;
            read.C = y.X;
            read.D = y.Y;
            read.Tx = at.X - shiftX;
            read.Ty = at.Y - shiftY;
            return true;
        }

        /// <summary>Whether the INSERT may have ATTRIBs: its record is followed by others, as an INSERT with attributes is by them and a SEQEND.</summary>
        internal bool HasFollowers => RecordCount > 1;

        /// <summary>
        /// Gets the ATTRIBs of the INSERT, as AutoCAD's <c>AttributeCollection</c>: the values it gives its block's attributes,
        /// in the order of the file, read as they stand; empty where it has none. Each ATTRIB is the same object while its
        /// record is there; <see cref="DxfAttributeCollection.AppendAttribute"/> adds one.
        /// </summary>
        public DxfAttributeCollection AttributeCollection =>
            _collection ?? (_collection = new DxfAttributeCollection(this));

        /// <summary>The ATTRIBs of the INSERT as they stand, in the order of the file.</summary>
        internal IReadOnlyList<DxfAttributeReference> Attributes()
        {
            int count = RecordCount;
            var attributes = new List<DxfAttributeReference>();

            for (int r = 1; r < count; r++)
            {
                if (RecordType(r) == "ATTRIB" && FollowerAt(r) is DxfAttributeReference attribute)
                {
                    attributes.Add(attribute);
                }
            }

            return attributes.AsReadOnly();
        }

        /// <summary>
        /// Adds an attribute made in code after the INSERT's other ATTRIBs, as <see cref="DxfAttributeCollection.AppendAttribute"/>
        /// says: the attributes-follow flag (66) and a SEQEND given to an INSERT that has none, the attribute's own layer kept.
        /// </summary>
        internal void AppendAttribute(DxfAttributeReference attribute)
        {
            if (attribute == null)
            {
                throw new ArgumentNullException(nameof(attribute));
            }

            if (attribute.IsResident || attribute.IsErased || attribute.Record != 0)
            {
                throw new InvalidOperationException(
                    "The ATTRIB is of a file or an INSERT already: append one made in code."
                );
            }

            if (attribute.Tag.Length == 0)
            {
                throw new ArgumentException(
                    "An ATTRIB is named by its tag: give it one before it is appended.",
                    nameof(attribute)
                );
            }

            // Its text style, as a TEXT's is checked when it is added; an INSERT in no drawing has its ATTRIBs checked when it is.
            if (IsResident)
            {
                CheckTextStyle(Item.File, null, attribute.WrittenTextStyle, nameof(attribute));
            }

            string layer = attribute.Layer;

            // Set again below, once the ATTRIB is among the INSERT's records: a name the setter would refuse there, a | of no
            // record of the drawing's own, is refused before anything is written.
            if (
                IsResident
                && !string.Equals(layer, Layer, StringComparison.Ordinal)
                && !Item.File.TakesBarName("LAYER", layer)
            )
            {
                DxfSymbolTable.CheckName(layer, nameof(attribute));
            }

            int count = RecordCount;
            bool ended = count > 1 && RecordType(count - 1) == "SEQEND";

            if (!ended)
            {
                SetInt(66, 1, 0);
            }

            InsertFollowerAt(ended ? count - 1 : count, attribute);

            if (!ended)
            {
                InsertFollowerAt(RecordCount, new DxfUnknownEntity(DxfFile.Detached("SEQEND", new DxfTypedValue[0])));
                GiveSeqendCurrentLook();
            }

            // A record put among an entity's takes the entity's layer; an ATTRIB keeps its own, as AutoCAD keeps it.
            attribute.Layer = layer;

            if (IsResident)
            {
                attribute.NameStyleWhereStandardIsGone();
            }

            if (IsResident && !Item.File.Supports(1015))
            {
                attribute.DropEmbedded();
            }
        }

        // The attributes an INSERT comes with are named a style as the INSERT joins the drawing, as each appended alone is.
        internal override void NameStyleWhereStandardIsGone()
        {
            foreach (DxfAttributeReference attribute in AttributeCollection.OfType<DxfAttributeReference>().ToList())
            {
                attribute.NameStyleWhereStandardIsGone();
            }
        }

        /// <summary>
        /// Gets or sets the units the block is drawn in, as <see cref="DxfBlockTableRecord.Units"/> reads them and as AutoCAD's
        /// <c>BlockUnit</c>; <see cref="DxfUnits.Undefined"/> where the drawing gives none.
        /// </summary>
        /// <value>Set, the units of the block itself (<see cref="DxfBlockTableRecord.Units"/>), as AutoCAD 2021 sets them: every INSERT of it reads them.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the unit set is not one of <see cref="DxfUnits"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on an INSERT of no block of a drawing, or on a block of a file older than R2000 (AC1015), or one erased.</exception>
        public DxfUnits BlockUnit
        {
            set
            {
                DxfBlockTableRecord block = BlockTableRecord
                    ?? throw new InvalidOperationException("The INSERT names no block of a drawing to give units.");
                block.Units = value;
            }
            get => BlockTableRecord?.Units ?? DxfUnits.Undefined;
        }

        /// <summary>
        /// Gets how a length of the block is scaled to the drawing by their units, as AutoCAD's <c>UnitFactor</c>: the
        /// block's <see cref="BlockUnit"/> against the drawing's <c>$INSUNITS</c>; 1 where either is
        /// <see cref="DxfUnits.Undefined"/>. A block drawn in inches inserted in a drawing of millimetres has 25.4; in one of
        /// metres, 0.0254. It is read from the file alone: the INSERT's <see cref="ScaleFactors"/> and
        /// <see cref="BlockTransform"/> do not take it in.
        /// </summary>
        public double UnitFactor
        {
            get
            {
                DxfBlockTableRecord record = BlockTableRecord;
                IReadOnlyList<DxfTypedValue> insunits = record?.File?.HeaderOf("$INSUNITS");
                double block = Millimetres((int)BlockUnit);
                double drawing =
                    insunits != null
                    && insunits.Count > 0
                    && int.TryParse(
                        insunits[0].Value?.Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int units
                    )
                        ? Millimetres(units)
                        : 0.0;
                return block > 0.0 && drawing > 0.0 ? block / drawing : 1.0;
            }
        }

        /// <summary>
        /// Gets whether the INSERT is exploded as a block reference, as AutoCAD's <c>TreatAsBlockRefForExplode</c>: true for
        /// every INSERT, which <see cref="Explode"/> breaks into its block's entities; false for a MINSERT, of one cell or more,
        /// which it refuses, as AutoCAD 2021 gave false for its MINSERTs of 3 by 2 cells and of one.
        /// </summary>
        public bool TreatAsBlockRefForExplode => !(this is DxfMInsertBlock);

        /// <summary>
        /// Gets whether the INSERT places a dynamic block, as AutoCAD's <c>IsDynamicBlock</c>: its block is one (its extension
        /// dictionary holds an evaluation graph, <see cref="DxfBlockTableRecord.IsDynamicBlock"/>), or is the anonymous block
        /// that stands for one, whose extended data <c>AcDbBlockRepBTag</c> names the dynamic block's BLOCK_RECORD by its handle
        /// (1005), as AutoCAD writes them and ezdxf reads them. An INSERT of a block of the extended data
        /// <c>AcDbDynamicBlockGUID</c> and no graph is not, nor one of its anonymous copy, though it keeps its
        /// <see cref="DynamicBlockTableRecord"/> and <see cref="AnonymousBlockTableRecord"/>, as AutoCAD 2021 read the INSERTs
        /// of Bore, PVI, Station and Valve of its samples (plugin D26b). An anonymous block whose tag names no block of the
        /// drawing is not, nor is an INSERT scaled unlike along its axes (by more than 1E-9 of the largest, a mirror alike), as AutoCAD 2021 read its INSERTs scaled
        /// (2, 3, 2) and (2, 2, 1) as not dynamic though they keep their <see cref="DynamicBlockTableRecord"/> and their
        /// <see cref="DynamicBlockReferencePropertyCollection"/>.
        /// </summary>
        /// <remarks>
        /// An INSERT of an anonymous copy that keeps nothing of its own, its extension dictionary with no entry
        /// AcDbBlockRepresentation, as a copy made without its dictionaries, is no dynamic block's, as AutoCAD 2021 reads it:
        /// <c>IsDynamicBlock</c> false and no properties, its block drawn as it stands.
        /// <see cref="DynamicBlockReferencePropertyCollection"/> reads the dynamic properties as AutoCAD saved them; a linear,
        /// XY, point, rotation, flip, visibility or lookup property of a block of the actions the library writes, or of the
        /// stretches and moves AutoCAD's Block Editor writes besides, is set by
        /// <see cref="DxfDynamicBlockReferenceProperty.Value"/>, the others are not; <see cref="ResetBlock"/> puts them all back
        /// to the block's own, and <see cref="GetDynamicGrips"/> gives the custom grips that drive them.
        /// <see cref="ConvertToStaticBlock(string)"/> makes the INSERT place a plain copy of what it draws.
        /// </remarks>
        public bool IsDynamicBlock =>
            !(this is DxfMInsertBlock)
            && Dynamic(out DxfBlockTableRecord anonymous) is DxfBlockTableRecord dynamic
            && dynamic.IsDynamicBlock
            && ScaledAlike()
            && Represents(anonymous);

        // Whether the INSERT of an anonymous copy says it stands for the dynamic block: by the entry
        // AcDbBlockRepresentation of its extension dictionary, without which AutoCAD 2021 reads no dynamic block. One of the
        // dynamic block itself needs none.
        private bool Represents(DxfBlockTableRecord anonymous) =>
            anonymous == null || ExtensionDictionary?.Contains(RepresentationEntry) == true;

        /// <summary>Whether the INSERT is scaled alike along its axes, within 1E-9 of the largest; a mirror is scaled alike.</summary>
        private bool ScaledAlike()
        {
            GeoVector3 factors = ScaleFactors;
            double x = Math.Abs(factors.X),
                y = Math.Abs(factors.Y),
                z = Math.Abs(factors.Z);
            double most = Math.Max(x, Math.Max(y, z));
            return Math.Abs(x - y) <= 1E-9 * most && Math.Abs(x - z) <= 1E-9 * most;
        }

        /// <summary>
        /// Gets the dynamic block the INSERT places, as AutoCAD's <c>DynamicBlockTableRecord</c>: the block whose anonymous
        /// copy it places, or its own block where that is the dynamic one; the INSERT's <see cref="BlockTableRecord"/> where it
        /// places no dynamic block, as AutoCAD gives it, and where the INSERT is a MINSERT: AutoCAD 2021 gave <c>*U1</c> for a
        /// MINSERT of <c>*U1</c>.
        /// </summary>
        public DxfBlockTableRecord DynamicBlockTableRecord =>
            (this is DxfMInsertBlock ? null : Dynamic(out _)) ?? BlockTableRecord;

        /// <summary>
        /// Gets the anonymous block that stands for the dynamic block the INSERT places, as AutoCAD's
        /// <c>AnonymousBlockTableRecord</c>: its own block where that is such a copy, <c>*U7</c> of the dynamic block BOLT;
        /// null where it places the dynamic block itself, or no dynamic block, and of a MINSERT.
        /// </summary>
        public DxfBlockTableRecord AnonymousBlockTableRecord
        {
            get
            {
                DxfBlockTableRecord anonymous = null;

                if (!(this is DxfMInsertBlock))
                {
                    Dynamic(out anonymous);
                }

                return anonymous;
            }
        }

        /// <summary>
        /// Gets the dynamic properties of the INSERT, as AutoCAD's <c>DynamicBlockReferencePropertyCollection</c>: a new list on
        /// each call, each property's value the one AutoCAD saved for this INSERT, or the dynamic block's own where it saved
        /// none, as for an INSERT of the dynamic block itself. Empty where the INSERT places no dynamic block, and for a MINSERT, which
        /// AutoCAD 2021 gave no properties. The value of a
        /// linear, XY, polar, point, rotation, flip, visibility, lookup, user parameter or block properties table property is set
        /// as AutoCAD sets it, where the block is one the library works out
        /// (<see cref="DxfDynamicBlockReferenceProperty.Value"/>); the others are read only.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each parameter of the block's evaluation graph (ACAD_EVALUATION_GRAPH under ACAD_ENHANCEDBLOCK of its BLOCK_RECORD's
        /// extension dictionary) gives its properties, in the order of the graph's nodes; the value saved is the XRECORD named
        /// by the parameter's node id under AcDbBlockRepresentation, AppDataCache and ACAD_ENHANCEDBLOCKDATA of the INSERT's
        /// extension dictionary. A linear parameter gives its distance; a polar one its distance and its angle; an XY one its
        /// distances along x and along y; a rotation one its angle from its base angle, in radians from nought up to a whole
        /// turn; a point one its position's x and y; a flip one its state, 0 or 1; a visibility one its state, the first of its
        /// states where none is saved; a lookup one the value its table gives. A length is scaled by the largest of the INSERT's
        /// scale factors, so that the door of Width 1 000 inserted at a scale of 2 gives 2 000, and a distance of 7.5 along x
        /// at the scale (2, 3, 2) 22.5, as AutoCAD 2021 read it. A value set's list is given where its flags hold 8, a list, as AutoCAD gave
        /// none of a list under the flags 1, 2 or 4, with the block's own value where the list was written without it, and
        /// a value set is taken to that list (plugin D26b). A linear, XY, polar, rotation or constraint parameter also gives, after its
        /// own properties, a hidden property Origin, its base point in the block's coordinates (a <see cref="GeoPoint3"/>, type 12,
        /// <see cref="DxfDynamicBlockReferenceProperty.Show"/> false, read and not set), as AutoCAD 2021 reads it (plugin GhDy3a); a
        /// loop that lists the properties as its palette does skips those that are not shown. Actions, grips, base point and alignment parameters
        /// give none.
        /// </para>
        /// <para>
        /// A block properties table gives the property of its name, Block Table1 as AutoCAD names it, a <see cref="short"/>: the
        /// index of the first row whose every parameter's column holds the value the INSERT shows, in the block's units, a
        /// distance or an angle within 1E-7, as AutoCAD 2021 read 200.00000001 as 200 and 200.0000002 as not (plugin D26b), a
        /// text alike, the visibility state among them; -1 where no row does; a column of an attribute definition is not
        /// matched; nothing allowed. AutoCAD 2021 read
        /// so the library's tables and its own samples (plugin D26): Fluorescent at 1 000 by 500 the row 4, Parking -1 for its
        /// Spaces of 1 that no row holds. The table is read after the properties of its columns, in its place in the graph's
        /// order. A user parameter the table made gives its value, a <see cref="string"/> (type 5) or a <see cref="double"/> of
        /// no units (type 1), named as its variable; a horizontal, a vertical, an aligned or a radial constraint parameter its
        /// distance, which is set, but for an aligned one, by solving the block's constraints, as
        /// <see cref="DxfDynamicBlockReferenceProperty.Value"/> says.
        /// </para>
        /// <para>
        /// Nothing is worked out anew when the values are read: they are those saved when the block was last evaluated, by
        /// AutoCAD or by a value set here, and a block whose geometry was changed by another program keeps the values saved. A
        /// record of saved data too short to be read gives the block's own value.
        /// </para>
        /// </remarks>
        public IReadOnlyList<DxfDynamicBlockReferenceProperty> DynamicBlockReferencePropertyCollection =>
            DxfDynamicProperties.Of(
                this,
                !(this is DxfMInsertBlock)
                && Dynamic(out DxfBlockTableRecord anonymous) is DxfBlockTableRecord dynamic
                && Represents(anonymous)
                    ? dynamic
                    : null
            );

        /// <summary>
        /// Gets the custom grips AutoCAD shows on the INSERT of a dynamic block selected, where its values put them: a new list
        /// on each call, in the order of the parameters of the block's graph. Empty where the INSERT places no dynamic block
        /// (<see cref="IsDynamicBlock"/>).
        /// </summary>
        /// <returns>
        /// The grips, each where the INSERT places it: of a linear or a polar parameter the grip at its end, of an XY parameter
        /// the grip at its end and then those at its two other corners (base x with end y, end x with base y), of a rotation
        /// parameter the grip at its end, of a flip parameter its grip, of a point, a visibility or a lookup parameter and of a
        /// block properties table its grip, where the parameter lists such a grip and gives a property that is not read only.
        /// The base grip of a linear or an XY parameter is given, after the end grip, where an action follows its base point (a
        /// stretch or a move of BaseXDelta and BaseYDelta, an array), a linear parameter's once the INSERT has saved its values,
        /// as AutoCAD 2021 showed it (plugin GhDy2a): its <see cref="DxfDynamicBlockGrip.Position"/> is the base point, and
        /// <see cref="DxfDynamicBlockReferenceProperty.MoveBasePoint"/> moves it. A polar parameter's base grip is not given,
        /// nor is any where no action follows the base point, as a value set moves the end alone; AutoCAD 2021 showed none of
        /// an XY parameter then (plugin GhDb1).
        /// </returns>
        /// <remarks>
        /// <para>
        /// A grip stands where the block puts it (the position of its grip object of the block's graph), moved as the point it
        /// follows moved from the block's own to where the INSERT saved it (as AutoCAD saved it, or a value set here): the end
        /// point of a parameter of two points, the base point of a flip parameter, the position of a point, a visibility or a
        /// lookup parameter. A flip's grip flipped is mirrored about the reflection line and points the other way.
        /// </para>
        /// <para>
        /// The door of AutoCAD 2021's Door - Metric sample at (0, 0) gives Door Size at (750, 0), Wall Thickness at (0, -100),
        /// Hinge at (375, -312.5), Swing at (375, -150) and Opening Angle at (-125, 375), as AutoCAD gave them (plugin GhDyn1);
        /// a rectangle of a Width from (0, 0) to (100, 0) set to 200 on an INSERT at (1 000, 500) gives Width at (1 200, 500),
        /// its base point (1 000, 500) and its direction (1, 0). A rectangle 100 by 50 of an XY parameter from (0, 0) to (100,
        /// 50) inserted at (1 000, 500) gives its grips at (1 100, 550), (1 000, 550) and (1 100, 500), as AutoCAD 2021 gave
        /// them (plugin GhDb1).
        /// </para>
        /// </remarks>
        public IReadOnlyList<DxfDynamicBlockGrip> GetDynamicGrips() =>
            IsDynamicBlock
                ? DxfDynamicProperties.Grips(this, Dynamic(out _))
                : new List<DxfDynamicBlockGrip>().AsReadOnly();

        /// <summary>
        /// Puts every dynamic property of the INSERT back to the dynamic block's own value, as AutoCAD's <c>ResetBlock</c> and
        /// its RESETBLOCK command do: the INSERT places the dynamic block itself again, and its representation data (the entry
        /// AcDbBlockRepresentation of its extension dictionary, with the values saved and the history of grip edits) is
        /// removed, the dictionary kept, as AutoCAD 2021 left it (plugin GhDyn1). The INSERT keeps its place, rotation and scale.
        /// An ATTRIB whose definition is locked in the block goes back to the definition's place, its words kept: one that a
        /// Width of 35 took from (30, 3) to (35, 3), or that was moved by hand, is at (30, 3) again, as AutoCAD 2021 put it; one
        /// not locked stays where it is; those of a mirrored INSERT go back too, their words readable as
        /// <see cref="DxfAttributeReference.SetAttributeFromBlock(GeoTransform3)"/> keeps them. The anonymous block it placed
        /// is left in the drawing, as AutoCAD left <c>*U2</c>. An INSERT that places the dynamic block itself already has its
        /// representation data removed where it keeps some, and is left as it is where it keeps none; one that places no
        /// dynamic block is left as it is.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is in no drawing or is erased.</exception>
        public void ResetBlock()
        {
            if (!IsResident || IsErased || Item.File.Database == null)
            {
                throw new InvalidOperationException(
                    "The INSERT of " + Name + " is in no drawing, or is erased, and is not reset."
                );
            }

            DxfBlockTableRecord dynamic = Dynamic(out DxfBlockTableRecord anonymous);
            DxfDBDictionary extension = ExtensionDictionary;
            bool kept = extension != null && extension.Contains("AcDbBlockRepresentation");

            // Not IsDynamicBlock, false for an INSERT scaled unlike, whose properties are set all the same.
            if (
                this is DxfMInsertBlock
                || dynamic?.IsDynamicBlock != true
                || !Represents(anonymous)
                || (anonymous == null && !kept)
            )
            {
                return;
            }

            if (anonymous != null)
            {
                BlockTableRecord = dynamic;
            }

            if (kept)
            {
                extension.Remove("AcDbBlockRepresentation");
            }

            // Each ATTRIB locked in the block goes back to its definition's place, wherever it was taken or moved.
            DxfDynamicBlockRepresentation.AttributesFromDefinitions(this, dynamic);

            GeometryHelperLog.Info(
                "DxfDatabase: the INSERT "
                    + (Handle ?? string.Empty)
                    + " of the dynamic block "
                    + dynamic.Name
                    + " is reset"
                    + (anonymous == null ? "." : " from " + anonymous.Name + ".")
            );
        }

        /// <summary>
        /// Gets the box the shapes of the block take where the INSERT places them, as AutoCAD's <c>GeometryExtentsBestFit</c>:
        /// the least and greatest x, y and z of each shape placed, not of the block's box placed, so that a block turned by 45
        /// degrees has the box of its shapes, not the larger one of its turned box; as <see cref="DxfEntity.GeometricExtents"/>
        /// gives them.
        /// </summary>
        /// <returns>The box, in the coordinates of the file.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is a MINSERT, as AutoCAD 2021 refused one of one
        /// cell and one of six (eInvalidExtents), places no shape the library reads, or would place more than the 2 000 000
        /// entities of <see cref="DxfReadOptions.MaxPlacedEntities"/>.</exception>
        public GeoAabb3 GeometryExtentsBestFit() => GeometryExtentsBestFit(GeoTransform3.Identity);

        /// <summary>
        /// Gets the box the shapes of the block take where the INSERT places them, then moved by a transformation, as AutoCAD's
        /// <c>GeometryExtentsBestFit(parentTransform)</c>: the transformation that places the block the INSERT is in, an
        /// outer INSERT's <see cref="BlockTransform"/>, so that an INSERT of BOLT inside FRAME has the box of its bolt where the
        /// INSERT of FRAME puts it. The INSERT of a block of the line from (0, 0, 0) to (0, 1, 0), turned by 90 degrees at
        /// (5, 0, 0), has the box (4, 0, 0) to (5, 0, 0); moved by (0, 10, 0), the box (4, 10, 0) to (5, 10, 0).
        /// </summary>
        /// <param name="parentTransform">The transformation, applied after the INSERT's own placing.</param>
        /// <returns>The box, in the coordinates the transformation takes the file's to.</returns>
        /// <remarks>
        /// The identity gives <see cref="DxfEntity.GeometricExtents"/> of an INSERT of a drawing; any other transformation, or
        /// an INSERT in no drawing, the box of the entities of <see cref="Explode"/> each moved by it, those of every cell of a
        /// MINSERT inside the block, an INSERT among them exploded in its turn, so that what the block now holds is what is
        /// measured. A MINSERT itself is refused, as AutoCAD 2021's <c>GeometryExtentsBestFit</c> refused it.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation flattens or shears an entity of the block that
        /// cannot hold it, or the block inserts itself.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is a MINSERT, places no shape the library reads, its
        /// drawing has no block of its name, or it would place more than the 2 000 000 entities of
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/>.</exception>
        public GeoAabb3 GeometryExtentsBestFit(GeoTransform3 parentTransform)
        {
            if (parentTransform == null)
            {
                throw new ArgumentNullException(nameof(parentTransform));
            }

            if (this is DxfMInsertBlock)
            {
                throw new InvalidOperationException(
                    "A MINSERT has no extents best fit, as AutoCAD 2021's GeometryExtentsBestFit refused its MINSERTs (eInvalidExtents): GeometricExtents gives its first cell's."
                );
            }

            if (IsResident && DxfOcsTransform.IsIdentity(parentTransform))
            {
                return GeometricExtents;
            }

            return Box(parentTransform, false);
        }

        /// <summary>
        /// Gets the box the block's placed shapes fill, as <see cref="DxfEntity.GeometricExtents"/> gives it, with any
        /// <see cref="DxfDBPoint"/> inside the block (or a nested block) boxed by the drawing's <see cref="DxfDatabase.Pdmode"/>
        /// and <see cref="DxfDatabase.Pdsize"/> transformed by the INSERT (as AutoCAD 2021 boxes one: scaled by the INSERT when
        /// <c>$PDSIZE &gt; 0</c>, empty when <c>$PDMODE</c> is 1 outside layer Defpoints). A REGION, 3DSOLID, BODY or surface of
        /// the block counts by the box of its faces where the INSERT puts it, turned, mirrored or scaled unevenly.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT places no shape with extents; a nest of more than
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/> entities that holds a body among them.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;

                if (database != null && DxfDBPoint.NeedsSymbolExtents(database.Pdmode, database.Pdsize))
                {
                    if (TryPlacedExtents(database.Pdmode, database.Pdsize, out GeoAabb3 extents))
                    {
                        return extents;
                    }

                    throw new InvalidOperationException(
                        "The " + Item.Type + " has no shape the library reads to give it extents."
                    );
                }

                DxfBlockTableRecord block = TryBlockToExplode(Item.File);

                // A nest of more bodies than the bound places nothing, whatever else it holds.
                if (block != null && block.HoldsBodies() && PassesTheBound(false))
                {
                    throw new InvalidOperationException(
                        "The INSERT of " + Name + " places nothing: more than the bound of entities."
                    );
                }

                if (block != null && block.HoldsBodies() && TryBaseExtents(out GeoAabb3 withBodies))
                {
                    return withBodies;
                }

                return base.GeometricExtents;
            }
        }

        /// <summary>
        /// Computes the box of the INSERT without throwing when it places no shape with extents (including a block containing
        /// only <c>$PDMODE = 1</c> points), for <see cref="DxfDatabase.UpdateExt"/>.
        /// </summary>
        internal bool TryExtents(int pdmode, double pdsize, out GeoAabb3 extents)
        {
            if (DxfDBPoint.NeedsSymbolExtents(pdmode, pdsize))
            {
                return TryPlacedExtents(pdmode, pdsize, out extents);
            }

            return TryBaseExtents(out extents);
        }

        private bool TryBaseExtents(out GeoAabb3 extents)
        {
            double[] box = null;

            // Told before anything is placed: a nest past the bound has no extents, the shapes it might give included.
            if (PassesTheBound(false))
            {
                extents = default;
                return false;
            }

            try
            {
                GrowBox(ref box, base.GeometricExtents);
            }
            catch (InvalidOperationException)
            {
                // Bodies, which the placed shapes do not have, may be all the block holds.
            }

            GrowByBodies(ref box, null, false);

            if (box == null)
            {
                extents = default;
                return false;
            }

            extents = new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
            return true;
        }

        // Whether the walk GrowByBodies takes would visit more entities than DxfReadOptions.MaxPlacedEntities, counted by
        // block and not by placement, so that a nest of 2^40 is told at once. A block met inside itself is not entered again,
        // and a count past the bound is not carried further.
        private bool PassesTheBound(bool firstCell)
        {
            DxfBlockTableRecord top = TryBlockToExplode(Item.File);

            if (top == null || top.IsLayout || top.IsFromExternalReference || !top.HoldsBodies())
            {
                return false;
            }

            long most = new DxfReadOptions().MaxPlacedEntities;
            var counted = new Dictionary<DxfBlockTableRecord, long>();
            var open = new HashSet<DxfBlockTableRecord> { top };
            var pending = new Stack<(DxfBlockTableRecord Block, List<DxfBlockReference> Inserts)>();
            pending.Push((top, null));

            while (pending.Count > 0)
            {
                (DxfBlockTableRecord block, List<DxfBlockReference> inserts) = pending.Pop();

                if (inserts == null)
                {
                    inserts = block.OfType<DxfBlockReference>().ToList();
                    pending.Push((block, inserts));

                    foreach (DxfBlockReference nested in inserts)
                    {
                        DxfBlockTableRecord inner = nested.TryBlockToExplode(nested.Item.File);

                        if (inner != null && !inner.IsLayout && inner.HoldsBodies() && open.Add(inner))
                        {
                            pending.Push((inner, null));
                        }
                    }

                    continue;
                }

                long total = block.Count();

                foreach (DxfBlockReference nested in inserts)
                {
                    DxfBlockTableRecord inner = nested.TryBlockToExplode(nested.Item.File);

                    if (inner != null && counted.TryGetValue(inner, out long cost))
                    {
                        total += cost * nested.CornerShifts(false).Count();
                    }

                    total = Math.Min(total, most + 1);
                }

                counted[block] = total;
            }

            return counted[top] * CornerShifts(firstCell).Count() > most;
        }

        // Grows a box by the ACIS bodies the INSERT places, moved by a transformation where one is given, of its first cell or of
        // every cell, and through the INSERTs inside, on a stack of their own; a block that inserts itself is not entered again.
        // The cells of a MINSERT differ by a move, so that those at its corners bound them all. A shape placed under an uneven
        // scale is no body's. False, the box as it was, where the nest passes the bound of entities placed.
        private bool GrowByBodies(ref double[] box, GeoTransform3 transform, bool firstCell)
        {
            DxfBlockTableRecord block = TryBlockToExplode(Item.File);

            if (block == null || block.IsLayout || block.IsFromExternalReference || !block.HoldsBodies())
            {
                return true;
            }

            if (PassesTheBound(firstCell))
            {
                return false;
            }

            var pending = new Stack<(DxfBlockReference Insert, GeoTransform3 Placing, int Depth)>();
            var path = new List<DxfBlockTableRecord>();
            pending.Push((this, transform, 0));

            while (pending.Count > 0)
            {
                (DxfBlockReference insert, GeoTransform3 outer, int depth) = pending.Pop();
                DxfBlockTableRecord placed = insert.TryBlockToExplode(insert.Item.File);
                path.RemoveRange(depth, path.Count - depth);

                if (placed == null || placed.IsLayout || !placed.HoldsBodies() || path.Contains(placed))
                {
                    continue;
                }

                path.Add(placed);
                GeoTransform3 own = insert.BlockTransform;

                foreach (GeoVector3 shift in insert.CornerShifts(firstCell && depth == 0))
                {
                    GeoTransform3 cell =
                        shift.X == 0.0 && shift.Y == 0.0 && shift.Z == 0.0
                            ? own
                            : GeoTransform3.Translation(shift).Multiply(own);
                    GeoTransform3 placing = outer == null ? cell : outer.Multiply(cell);

                    foreach (DxfEntity entity in placed)
                    {
                        if (entity is DxfBlockReference nested)
                        {
                            pending.Push((nested, placing, depth + 1));
                        }
                        else if (
                            entity is DxfUnknownEntity body
                            && DxfUnknownEntity.IsAcisBody(body.DxfName)
                            && body.PlacedBodyBox(placing) is GeoAabb3 extents
                        )
                        {
                            GrowBox(ref box, extents);
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Fast path for INSERT extents when <c>$PDMODE</c>/<c>$PDSIZE</c> affects POINTs: boxes every non-POINT shape via
        /// <see cref="DxfInsert.Place"/> (matching <see cref="DxfEntity.GeometricExtents"/> without cloning entities) and adds
        /// only the cached block POINT symbols transformed by the INSERT. Falls back to <see cref="TryBaseExtents"/> if the
        /// symbol path throws <see cref="InvalidOperationException"/>.
        /// </summary>
        private bool TryPlacedExtents(int pdmode, double pdsize, out GeoAabb3 extents)
        {
            if (!(Item.Shape is DxfInsert dxfInsert))
            {
                extents = default;
                return false;
            }

            DxfBlockTableRecord block = TryBlockToExplode(Item.File);

            if (block == null || block.IsLayout || block.IsFromExternalReference)
            {
                extents = default;
                return false;
            }

            DxfBlockTableRecord.BlockPointSet points;

            try
            {
                points = block.GetPointSet(Item.File);
            }
            catch (InvalidOperationException)
            {
                return TryBaseExtents(out extents);
            }

            if (points.Items.Length == 0)
            {
                return TryBaseExtents(out extents);
            }

            DxfReader.Placing placing = dxfInsert.Place();
            double[] box = null;
            bool sawPoint = false;

            foreach (DxfShape placed in placing.Entities)
            {
                if (string.Equals(placed.Type, "POINT", StringComparison.Ordinal))
                {
                    sawPoint = true;
                    continue;
                }

                object shape = placed.Shape;

                if (!DxfWriter.CanWrite(shape))
                {
                    continue;
                }

                double[] part = DxfWriter.ExtentsOf(shape);

                if (part == null)
                {
                    continue;
                }

                GrowBox(ref box, part);
            }

            if (!GrowByBodies(ref box, null, false))
            {
                extents = default;
                return false;
            }

            if (sawPoint && (!DxfDBPoint.IsModeOneInvisible(pdmode) || points.HasDefpoints))
            {
                try
                {
                    AddPointSymbols(dxfInsert, block.Origin, points.Items, pdmode, pdsize, ref box);
                }
                catch (InvalidOperationException)
                {
                    return TryBaseExtents(out extents);
                }
            }

            if (box == null)
            {
                extents = default;
                return false;
            }

            extents = new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
            return true;
        }

        /// <summary>
        /// The box of what the INSERT explodes into, each entity moved by a transformation, an INSERT among them measured in its
        /// turn: of its first cell alone, or of every cell of a MINSERT.
        /// </summary>
        private protected GeoAabb3 Box(GeoTransform3 transform, bool firstCell)
        {
            DxfDatabase database = (IsResident ? Item.File : Item.File.Origin)?.Database;
            int pdmode = database?.Pdmode ?? 0;
            double pdsize = database?.Pdsize ?? 0.0;
            double[] box = null;
            var walk = new Walk(Name, BlockToExplode(Item.File).Name);
            Measure(this, transform, walk, firstCell, pdmode, pdsize, ref box);

            if (!GrowByBodies(ref box, transform, firstCell) || box == null)
            {
                throw new InvalidOperationException(
                    "The INSERT of " + Name + " places no shape the library reads to give it extents."
                );
            }

            return new GeoAabb3(new GeoPoint3(box[0], box[1], box[2]), new GeoPoint3(box[3], box[4], box[5]));
        }

        /// <summary>
        /// Computes the 2D bounds of the block's placed geometry in a clip coordinate system, reusing <see cref="Box"/>;
        /// false when the block has no measurable geometry or the transformation cannot be applied.
        /// </summary>
        internal bool TryClipBounds(GeoTransform3 transform, out GeoPoint2 min, out GeoPoint2 max)
        {
            min = default;
            max = default;

            if (!IsResident || IsErased || transform == null)
            {
                return false;
            }

            try
            {
                GeoAabb3 box = Box(transform, false);
                min = new GeoPoint2(box.Min.X, box.Min.Y);
                max = new GeoPoint2(box.Max.X, box.Max.Y);
                return Guard.IsFinite(min.X) && Guard.IsFinite(min.Y) && Guard.IsFinite(max.X) && Guard.IsFinite(max.Y);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Explodes the INSERT into the block it is in, as AutoCAD's <c>ExplodeToOwnerSpace</c>: the entities
        /// <see cref="Explode"/> gives, an ATTDEF of the block among them, appended to the INSERT's owner, model space for
        /// one of model space, in the order of the block, with handles of their own. The INSERT itself is kept, with its
        /// ATTRIBs, as AutoCAD keeps it: <c>insert.ExplodeToOwnerSpace(); insert.Erase();</c> explodes it as AutoCAD's EXPLODE
        /// does, the attributes turned back into their definitions. A MINSERT gives its first cell alone, as AutoCAD 2021's
        /// <c>ExplodeToOwnerSpace</c> did: its MINSERT of a circle of radius 3 in 3 columns by 2 rows made one circle, that at
        /// the MINSERT's insertion point.
        /// </summary>
        /// <remarks>
        /// An entity the drawing cannot hold, as the ELLIPSE a circle comes out as under a scale unlike along its axes in a
        /// drawing of R12, is refused: those appended before it are erased again, the drawing as it was but for the handles
        /// given on the way.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is in no drawing, is erased, its drawing has no
        /// block of its name, or exploding would make more than the 2 000 000 entities of
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing cannot hold an entity exploding makes, or the block
        /// inserts itself.</exception>
        public void ExplodeToOwnerSpace()
        {
            if (!(IsResident && Owner is DxfBlockTableRecord owner))
            {
                throw new InvalidOperationException(
                    "The INSERT of "
                        + Name
                        + " is in no block of a drawing to be exploded into: append it to one first."
                );
            }

            IReadOnlyList<DxfEntity> parts = FirstCell(IntoSpace);
            var appended = new List<DxfEntity>(parts.Count);

            try
            {
                foreach (DxfEntity part in parts)
                {
                    owner.AppendEntity(part);
                    appended.Add(part);
                }
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                for (int i = appended.Count - 1; i >= 0; i--)
                {
                    appended[i].Erase();
                }

                throw;
            }
        }

        /// <summary>
        /// Makes the INSERT of a dynamic block place a block of its own name that draws what it draws now, as AutoCAD's
        /// <c>ConvertToStaticBlock(newBlockName)</c>: a new block of that name, its origin and units those of the block it
        /// places, the anonymous copy AutoCAD made for it (<see cref="AnonymousBlockTableRecord"/>) or the dynamic block itself,
        /// holding copies of that block's entities, as <see cref="DxfDatabase.WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> copies them; the INSERT's
        /// 2 named it, and the entry <c>AcDbBlockRepresentation</c> of its extension dictionary, which ties it to the dynamic
        /// block, taken out. The INSERT is then no dynamic block's, its attributes kept as they are; the anonymous block stays
        /// for the other INSERTs that place it.
        /// </summary>
        /// <param name="newBlockName">The name of the new block.</param>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name is one AutoCAD does not take, or that of a block of the
        /// drawing already, letters of either case the same; or when an INSERT of the drawing names a block of that name, which
        /// it has not, and the new block would come to insert itself through it: P holding an INSERT of MM, a block the drawing
        /// has not, and the dynamic block's copy an INSERT of P, MM would place P and P that MM. Nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is in no drawing, is erased, or places no dynamic
        /// block, as AutoCAD refuses a reference that is not dynamic.</exception>
        public void ConvertToStaticBlock(string newBlockName)
        {
            if (newBlockName == null)
            {
                throw new ArgumentNullException(nameof(newBlockName));
            }

            DxfSymbolTable.CheckName(newBlockName, nameof(newBlockName));
            DxfBlockTableRecord source = StaticSource(out DxfDatabase database);

            if (database.BlockTable.Has(newBlockName))
            {
                throw new ArgumentException(
                    "The drawing has a block named " + newBlockName + " already, letters of either case the same.",
                    nameof(newBlockName)
                );
            }

            MakeStatic(database, source, new DxfBlockTableRecord { Name = newBlockName }, false);
        }

        /// <summary>
        /// Makes the INSERT of a dynamic block place an anonymous block that draws what it draws now, as AutoCAD's
        /// <c>ConvertToStaticBlock()</c>: as <see cref="ConvertToStaticBlock(string)"/> does, the new block named as AutoCAD
        /// names one itself, the first of <c>*U1</c>, <c>*U2</c> and on the drawing has no block of and no INSERT of it names,
        /// and flagged anonymous (70 of 1).
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is in no drawing, is erased, or places no dynamic
        /// block.</exception>
        public void ConvertToStaticBlock()
        {
            DxfBlockTableRecord source = StaticSource(out DxfDatabase database);
            MakeStatic(
                database,
                source,
                new DxfBlockTableRecord { Name = database.BlockTable.FreeAnonymousName("*U"), MadeFlags = 1 },
                true
            );
        }

        /// <summary>The block a dynamic INSERT draws, its anonymous copy or the dynamic block itself, and its drawing; refused for an INSERT that places none.</summary>
        private DxfBlockTableRecord StaticSource(out DxfDatabase database)
        {
            database = IsResident ? Item.File.Database : null;

            if (database == null || IsErased)
            {
                throw new InvalidOperationException(
                    "The INSERT of " + Name + " is in no drawing, or is erased, and is not made static."
                );
            }

            DxfBlockTableRecord dynamic = Dynamic(out DxfBlockTableRecord anonymous);

            if (dynamic == null)
            {
                throw new InvalidOperationException(
                    "The INSERT of " + Name + " places no dynamic block to make static."
                );
            }

            return anonymous ?? dynamic;
        }

        /// <summary>Fills a new block with copies of a block's entities and makes the INSERT place it, as <see cref="ConvertToStaticBlock(string)"/> says.</summary>
        private void MakeStatic(
            DxfDatabase database,
            DxfBlockTableRecord source,
            DxfBlockTableRecord made,
            bool anonymous
        )
        {
            made.Origin = source.Origin;
            made.MadeFlags |= source.HasAttributeDefinitions ? 2 : 0;

            if (Item.File.Supports(1015))
            {
                made.Units = source.Units;
            }

            // A block of a name an INSERT of the drawing gives is placed by that INSERT once made: refused, before anything is
            // written, where a block it is to insert comes back so to it. An anonymous name is one no INSERT gives.
            HashSet<string> now = null;

            if (!anonymous && Item.File.InsertNames(made.Name, ref now))
            {
                var placed = new List<string>();

                foreach (DxfEntity entity in source)
                {
                    if (entity is DxfBlockReference reference)
                    {
                        placed.Add(reference.Name);
                    }
                }

                Item.File.CheckRounds(Item.File, new List<DxfFileBlock>(), made.Name, placed, "newBlockName");
            }

            if (anonymous)
            {
                database.BlockTable.AddAnonymous(made);
            }
            else
            {
                database.BlockTable.Add(made);
            }

            database.WblockCloneObjects(new List<DxfEntity>(source), made);
            BlockTableRecord = made;
            DxfDBDictionary extension = ExtensionDictionary;

            if (extension != null && extension.Contains("AcDbBlockRepresentation"))
            {
                extension.Remove("AcDbBlockRepresentation");
            }

            GeometryHelperLog.Info(
                "DxfDatabase: the INSERT "
                    + (Handle ?? string.Empty)
                    + " of the dynamic block "
                    + source.Name
                    + " places the static block "
                    + made.Name
                    + "."
            );
        }

        /// <summary>
        /// Gets the entities of the block placed where the INSERT puts them, as AutoCAD's <c>Explode</c> gives them: new
        /// entities in no file, one level down, so that an INSERT in the block comes out an INSERT, and an ATTDEF of the block a
        /// <see cref="DxfAttributeDefinition"/> placed as the rest are. The INSERT's ATTRIBs are not among them: their values
        /// stay where they are, in <see cref="AttributeCollection"/>. A MINSERT of more than one cell is refused, as AutoCAD
        /// refuses one (see <see cref="DxfMInsertBlock.Explode"/>).
        /// </summary>
        /// <returns>The entities, in the order of the block, each of its own look; to be added to a drawing by
        /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>. The INSERT of BOLT whose block holds a CIRCLE, a LINE and
        /// the ATTDEF MARK, and which gives MARK the value B-12, explodes into a <see cref="DxfCircle"/>, a <see cref="DxfLine"/>
        /// and the <see cref="DxfAttributeDefinition"/> MARK; B-12 is not among them.</returns>
        /// <remarks>
        /// <para>
        /// An entity whose class can be moved by the block's placing is a copy of it moved so, as
        /// <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/> gives it. One the placing cannot keep its class under, as a
        /// circle scaled unlike along its two axes, is made of the shapes <see cref="DxfReader"/> places of it alone, written as
        /// <see cref="DxfWriter"/> writes them, an ELLIPSE for that circle, with its look; nothing nested is placed for it. An
        /// INSERT in the block that cannot hold the placing, one turned in its block under a scale unlike along the world's
        /// axes, is exploded in its turn and its parts placed, so that what is drawn stays where it was; a MINSERT so exploded
        /// comes out in every one of its cells (a circle in 3 columns by 2 rows, six ellipses), not the first alone. A type the
        /// library neither moves nor reads, as an OLE2FRAME, is left out; a REGION, a 3DSOLID, a BODY or a surface is moved
        /// with the rest (<see cref="DxfEntity.TransformBy(GeoTransform3)"/>), and left out, as AutoCAD 2021's EXPLODE leaves it,
        /// where the placing scales unlike along its axes, and a surface the library does not move; and so are a MULTILEADER and an ACAD_TABLE under a
        /// placing that scales them unlike along their axes or shears them, which they do not hold.
        /// </para>
        /// <para>
        /// The entities are made in a drawing of R2018: an ELLIPSE or a SPLINE that a circle or an arc comes out as under a scale
        /// unlike along its axes is refused by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> in a drawing of R12,
        /// which has no such type.
        /// </para>
        /// <para>
        /// An attribute definition of the block that comes out of an INSERT of model space or paper space is placed by its tag
        /// before it is moved, where the drawing has its fonts, as AutoCAD 2021 does: held by the right at -20 and inserted at a
        /// scale of -1, 1, it comes out held at 20 and reads from there on.
        /// </para>
        /// <para>
        /// What exploding makes is counted before any INSERT of the block is exploded in its turn, and held to the bound the reader
        /// holds the INSERTs it places to, <see cref="DxfReadOptions.MaxPlacedEntities"/>'s 2 000 000: each entity given, and each
        /// INSERT moved or exploded on the way through the nest; past it, nothing is given. A block of 100 INSERTs, each turned by 20 degrees, of a block of 100 INSERTs turned by 10
        /// degrees of a block of 100 lines, inserted stretched to twice its width, comes out as 1 000 000 lines, its INSERTs
        /// exploded all the way down; the same with 200 lines in the last block is refused. An INSERT that has to be exploded in
        /// its turn, of a block already being exploded further out, would have the block insert itself without end, and is
        /// refused too; one that holds the placing comes out an INSERT, as the block's other INSERTs do.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when an INSERT in the nest that has to be exploded in its turn is of a block
        /// already being exploded, so that the block would insert itself.</exception>
        /// <exception cref="InvalidOperationException">Thrown when exploding would make more than 2 000 000 entities, the bound of
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no block of the INSERT's name.</exception>
        public override IReadOnlyList<DxfEntity> Explode() => FirstCell(IntoSpace);

        /// <summary>
        /// Moves, turns, scales or mirrors the INSERT, as AutoCAD's <c>TransformBy</c> does, and as ezdxf's <c>transform()</c>
        /// carries one: its system carried to the one the transformation makes of it, its scale factors stretched as its axes
        /// are, and its ATTRIBs moved by the same transformation. Mirrored, its factor along x is turned negative and the one
        /// along y keeps its sign, as AutoCAD 2021 writes it: one of (1, 1) mirrored about the y axis is (-1, 1) at no angle, and
        /// about the x axis (-1, 1) at 180 degrees. Its angle is written from nought to a whole turn, as AutoCAD 2021's ROTATE writes it: one turned by -30 degrees is written 330.
        /// An annotative one's contexts are carried each from its own point, angle and factors, as AutoCAD 2021 carries them: turned 30
        /// degrees about the origin, the valve's context of 1:2 at (-50, 279.776) turned 10 degrees went to (-183.189, 217.293)
        /// turned 40 (check D35b).
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the transformation would shear the block, its axes no longer square,
        /// which an INSERT does not hold, or flattens it.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the INSERT is erased.</exception>
        private protected override void TransformEntity(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            // The identity leaves the INSERT and its ATTRIBs as they are: no angle is taken through degrees and back.
            if (DxfOcsTransform.IsIdentity(transform))
            {
                return;
            }

            GeoVector3 normalNow = Normal;
            GeoVector3 scaleNow = OwnScale();
            double degreesNow = GetDouble(50, 0.0);
            GeoPoint3 insert = System(
                GetPoint(10, Origin),
                scaleNow,
                degreesNow,
                normalNow,
                transform,
                nameof(transform),
                _exploding,
                out GeoVector3 scale,
                out double degrees,
                out GeoVector3 normal,
                out double xStretch,
                out double yStretch
            );
            KeyValuePair<int, string>[] array = ArrayGroups(xStretch, yStretch);

            // The contexts of an annotative one are carried each as its record is, from its own point, angle and factors, as
            // AutoCAD 2021 carries them (check D35b); worked out before the record is written, and written after it.
            List<KeyValuePair<ContextGroups, double[]>> contexts = null;
            ShownContexts held = Shown(out _);

            if (held != null)
            {
                GeoPoint3 own = GetPoint(10, Origin);
                contexts = new List<KeyValuePair<ContextGroups, double[]>>(held.All.Count);

                foreach (DxfItem item in held.All)
                {
                    ContextGroups context = ContextGroups.Read(item, ContextCodes);
                    double[] numbers = context.Copy();
                    var at = new GeoPoint3(
                        context.Value(AtX, own.X),
                        context.Value(AtY, own.Y),
                        context.Value(AtZ, own.Z)
                    );
                    var factors = new GeoVector3(
                        context.Value(ScaledX, scaleNow.X),
                        context.Value(ScaledY, scaleNow.Y),
                        context.Value(ScaledZ, scaleNow.Z)
                    );
                    GeoPoint3 moved = System(
                        at,
                        factors,
                        context.Value(AtDegrees, degreesNow),
                        normalNow,
                        transform,
                        nameof(transform),
                        _exploding,
                        out GeoVector3 scaled,
                        out double turned,
                        out _,
                        out _,
                        out _
                    );
                    numbers[AtX] = moved.X;
                    numbers[AtY] = moved.Y;
                    numbers[AtZ] = moved.Z;
                    numbers[ScaledX] = scaled.X;
                    numbers[ScaledY] = scaled.Y;
                    numbers[ScaledZ] = scaled.Z;
                    numbers[AtDegrees] = turned;
                    contexts.Add(new KeyValuePair<ContextGroups, double[]>(context, numbers));
                }
            }

            SetGroups(
                Join(
                    PointGroups(10, insert, Origin),
                    Factor(41, scale.X, scaleNow.X),
                    Factor(42, scale.Y, scaleNow.Y),
                    Factor(43, scale.Z, scaleNow.Z),
                    Same(degrees, degreesNow)
                        ? new KeyValuePair<int, string>[0]
                        : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(degrees + 0.0)) },
                    array,
                    NormalGroups(normal)
                )
            );

            WriteMoved(contexts);
            Carry(Attributes(), transform);
        }

        /// <summary>
        /// Gives a copy of an INSERT of a dynamic block, added to the INSERT's own drawing, the INSERT's representation (the
        /// entry AcDbBlockRepresentation of its extension dictionary, with the values its parameters are set to), as AutoCAD
        /// 2021's MIRROR and COPY keep it (check mirror-3 GHM3B): a door flipped, copied, places the same anonymous block and
        /// reads Hand 1. Each object of the entry is copied as it is but its handle and owner, its pointers left naming what
        /// they name; nothing is done where the copy has the entry already, or the INSERT none.
        /// </summary>
        /// <param name="source">The INSERT copied.</param>
        internal void KeepRepresentationOf(DxfBlockReference source)
        {
            const string Name = "AcDbBlockRepresentation";

            if (
                !IsResident
                || !source.IsResident
                || source.Item.File != Item.File
                || !(DxfDynamicProperties.Entry(source.ExtensionDictionary, Name) is DxfDBDictionary from)
                || DxfDynamicProperties.Entry(ExtensionDictionary, Name) != null
            )
            {
                return;
            }

            CreateExtensionDictionary();
            CopyEntry(ExtensionDictionary, Name, from);
        }

        /// <summary>Copies an object of a dictionary, and a dictionary's entries in their order, into another dictionary under a name.</summary>
        private static void CopyEntry(DxfDBDictionary owner, string name, DxfDBObject value) =>
            Write(owner, name, Held(value));

        /// <summary>What an object of a dictionary holds, and a dictionary's entries in their order.</summary>
        private static HeldEntry Held(DxfDBObject value)
        {
            IReadOnlyList<DxfTypedValue> groups = value.Item.File.GroupsOf(value.Item);
            int start = 0;

            while (start < groups.Count && groups[start].TypeCode != 100)
            {
                start++;
            }

            var dictionary = value as DxfDBDictionary;
            var held = new HeldEntry { Type = value.Item.Type };

            // Its own extension dictionary, which its groups from the first marker on do not hold: a clip turned inside out
            // keeps the round trip there.
            if (value.ExtensionDictionary is DxfDBDictionary extension)
            {
                held.Extension = Held(extension);
            }

            // A dictionary's entries are held by themselves.
            for (int i = start; i < groups.Count && !(dictionary != null && groups[i].TypeCode == 3); i++)
            {
                held.Groups.Add(groups[i]);
            }

            if (dictionary != null)
            {
                held.Entries = new List<KeyValuePair<string, HeldEntry>>();

                foreach (DxfDBDictionaryEntry entry in dictionary)
                {
                    held.Entries.Add(new KeyValuePair<string, HeldEntry>(entry.Key, Held(entry.Value)));
                }
            }

            return held;
        }

        private static void Write(DxfDBDictionary owner, string name, HeldEntry held)
        {
            DxfItem made = owner.Add(name, held.Type, b =>
            {
                foreach (DxfTypedValue group in held.Groups)
                {
                    b.Group(group.TypeCode, group.Value);
                }
            });

            if (held.Entries == null && held.Extension == null)
            {
                return;
            }

            DxfDBObject copy = DxfDBObject.OfObject(made);

            foreach (
                KeyValuePair<string, HeldEntry> entry in held.Entries ?? new List<KeyValuePair<string, HeldEntry>>()
            )
            {
                Write((DxfDBDictionary)copy, entry.Key, entry.Value);
            }

            if (held.Extension != null)
            {
                copy.CreateExtensionDictionary();

                foreach (KeyValuePair<string, HeldEntry> entry in held.Extension.Entries)
                {
                    Write(copy.ExtensionDictionary, entry.Key, entry.Value);
                }
            }
        }

        /// <summary>
        /// Holds on a copy in no file what the INSERT of a dynamic block is set to, as AutoCAD 2021's COPY, deep clone and
        /// WblockCloneObjects keep it, until the copy is added to a drawing (<see cref="WriteCopiedRepresentation"/>).
        /// </summary>
        private protected override void Copied(DxfEntity original)
        {
            DxfItem source = original.Item;

            // A copy of a piece in no file carries the clip the piece does.
            Item.ClippedAs = source.ClippedAs;

            Item.CopiedRepresentation = source.CopiedRepresentation
                ?? (
                    original.IsResident
                    && source.File.ExtensionDictionaryOf(source) != null
                    && DxfDynamicProperties.Entry(original.ExtensionDictionary, RepresentationEntry)
                        is DxfDBObject value
                        ? Held(value)
                        : null
                );
        }

        /// <summary>
        /// Writes the clip a piece of an exploded reference carried (<see cref="KeepsClipsOfNested"/>), once it is in a
        /// drawing.
        /// </summary>
        /// <param name="nested">The INSERT the piece was made of, taken from the piece before it was added; null for none. Its
        /// clip is read only now: an explode made to draw or measure by reads none.</param>
        internal void WriteCopiedClip(DxfBlockReference nested)
        {
            if (
                nested == null
                || nested.IsErased
                || !Item.File.HasMarkers
                || !(DxfDynamicProperties.Entry(nested.ExtensionDictionary, FilterEntry) is DxfDBDictionary filters)
                || SpatialFilter != null
            )
            {
                return;
            }

            CreateExtensionDictionary();

            if (DxfDynamicProperties.Entry(ExtensionDictionary, FilterEntry) == null)
            {
                CopyEntry(ExtensionDictionary, FilterEntry, filters);
            }
        }

        // Whether exploding the reference keeps the clips of the INSERTs in its block, as AutoCAD 2021's EXPLODE does: its three
        // factors alike in size. 1 and 1.0000000000001 keep them, 1 and 1.00000000001 do not.
        private bool KeepsClipsOfNested()
        {
            GeoVector3 scale = OwnScale();
            var alike = new Tolerance(1E-12, 1E-12);
            double x = Math.Abs(scale.X);
            return Math.Abs(x - Math.Abs(scale.Y)) <= alike.EqualPoint
                && Math.Abs(x - Math.Abs(scale.Z)) <= alike.EqualPoint;
        }

        /// <summary>
        /// Writes what a copy just added to the drawing of its original was set to: the entry AcDbBlockRepresentation of its
        /// extension dictionary, by which its properties read as the original's. A copy added to another drawing is given none
        /// here: its dynamic block is not brought by it.
        /// </summary>
        /// <param name="held">What the copy carried, taken from it before it was added; null for none.</param>
        internal void WriteCopiedRepresentation(HeldEntry held)
        {
            if (held == null || !Item.File.KeepsDynamicBlocks)
            {
                return;
            }

            CreateExtensionDictionary();

            if (DxfDynamicProperties.Entry(ExtensionDictionary, RepresentationEntry) == null)
            {
                Write(ExtensionDictionary, RepresentationEntry, held);
            }
        }

        private const string RepresentationEntry = "AcDbBlockRepresentation";

        /// <summary>An object of an extension dictionary held in no file.</summary>
        internal sealed class HeldEntry
        {
            internal string Type;
            internal HeldEntry Extension;
            internal readonly List<DxfTypedValue> Groups = new List<DxfTypedValue>();
            internal List<KeyValuePair<string, HeldEntry>> Entries;
        }

        private const string FilterEntry = "ACAD_FILTER";
        private const string SpatialEntry = "SPATIAL";

        /// <summary>
        /// Gets the clip boundary of the reference, as AutoCAD's XCLIP keeps it: the SPATIAL_FILTER under the name SPATIAL in the
        /// dictionary ACAD_FILTER of its extension dictionary; null where it has none, as one not clipped.
        /// </summary>
        public DxfSpatialFilter SpatialFilter =>
            DxfDynamicProperties.Entry(ExtensionDictionary, FilterEntry) is DxfDBDictionary filters
                ? DxfDynamicProperties.Entry(filters, SpatialEntry) as DxfSpatialFilter
                : null;

        /// <summary>
        /// The clip boundary the display draws by: <see cref="SpatialFilter"/>, looked for only where the INSERT's record opens
        /// with its extension dictionary, as AutoCAD and ezdxf write it, so that drawing 100 000 references reads no more of each
        /// than the few groups that open it.
        /// </summary>
        internal DxfSpatialFilter DrawnFilter =>
            IsResident && Item.File.OpensWithExtensionDictionary(Item) ? SpatialFilter : null;

        /// <summary>
        /// Gets the clip boundary as a ring of points in the coordinates of the block the reference places, those its entities
        /// have in the block, so that <see cref="BlockTransform"/> carries the ring to where the clip stands in the world: a block
        /// whose origin is (10, 20) clipped to the rectangle that, as the reference stands, covers its lower left corner 40 by 30
        /// is the ring (10, 20), (50, 20), (50, 50), (10, 50), whatever the reference is moved, turned or scaled to afterwards, and
        /// one whose origin is (1000, 500), inserted at (5000, 2000) and clipped to the world (5020, 2020) to (5080, 2080), is the
        /// ring (1020, 520) to (1080, 580), as AutoCAD 2021 draws it. A rectangle's two corners are given as the four of a ring.
        /// Null where the reference is not clipped; given whether the clip is on (<see cref="DxfSpatialFilter.IsEnabled"/>) or
        /// off. Of an external reference the ring is in the drawing's own coordinates, base point and all, as AutoCAD 2021 keeps
        /// it: a boundary of a drawing whose base point is (70, 0, 0), attached at (100, 0, 0), that stands at x 130 to 190 of the
        /// world is the ring x 100 to 160.
        /// </summary>
        public IReadOnlyList<GeoPoint2> ClipOutline
        {
            get
            {
                DxfSpatialFilter filter = SpatialFilter;

                if (filter == null)
                {
                    return null;
                }

                IReadOnlyList<GeoPoint2> ring = filter.GetRing();
                return ring.Count < 3 ? null : ring;
            }
        }

        /// <summary>
        /// A point of the clip boundary as the reference stands in the world: the point taken into the block through the filter's
        /// matrices and placed by <see cref="BlockTransform"/>, as <see cref="ClipOutline"/> does for the whole ring.
        /// </summary>
        internal GeoPoint3 ClipPointInWorld(DxfSpatialFilter filter, GeoPoint2 clipPoint) =>
            BlockTransform.Transform(filter.ToBlock(clipPoint));

        /// <summary>
        /// The way back from <see cref="ClipPointInWorld"/>: the point of the clip coordinate system that stands at a point of
        /// the world, its height above the boundary's plane left out.
        /// </summary>
        /// <returns>false where the reference or the filter flattens space.</returns>
        internal bool TryClipPointOfWorld(DxfSpatialFilter filter, GeoPoint3 world, out GeoPoint2 clipPoint)
        {
            clipPoint = default;

            if (!BlockTransform.TryGetInverse(out GeoTransform3 unplaced, new Tolerance(1E-12, 1E-12)))
            {
                return false;
            }

            return filter.TryFromBlock(unplaced.Transform(world), out clipPoint);
        }

        /// <summary>
        /// What the display draws a clipped reference by besides <see cref="ClipOutline"/>: the ring the clip cuts the block's plane
        /// in (the outline itself where the boundary's plane is the block's or parallel to it, which is every clip the presenter
        /// makes), and the clipping planes of Clipdepth, null where it has none.
        /// </summary>
        /// <param name="filter">The filter of the reference.</param>
        /// <param name="outline">The <see cref="ClipOutline"/>.</param>
        /// <param name="section">The ring the block is shown in, in the same coordinates as the outline.</param>
        /// <param name="slab">The planes.</param>
        internal void GetClipView(
            DxfSpatialFilter filter,
            IReadOnlyList<GeoPoint2> outline,
            out IReadOnlyList<GeoPoint2> section,
            out DxfSpatialFilter.Slab slab
        )
        {
            IReadOnlyList<GeoPoint2> cut = GetClipSectionAt(filter, 0.0);
            slab = filter.GetSlab();
            section = cut != null && cut.Count == outline.Count ? cut : outline;
        }

        /// <summary>
        /// The ring the clip's prism cuts a plane of the block in, in the same coordinates as <see cref="ClipOutline"/>: the plane is
        /// level with the block's own, at a height in the coordinates its entities have.
        /// </summary>
        /// <param name="filter">The filter of the reference.</param>
        /// <param name="height">The height of the plane in the block's coordinates, 0 for the plane a block is drawn in.</param>
        /// <returns>The ring; null where the boundary's plane is parallel to the block's, and <see cref="ClipOutline"/> is the ring.</returns>
        internal IReadOnlyList<GeoPoint2> GetClipSectionAt(DxfSpatialFilter filter, double height) =>
            filter.GetSectionRing(height);

        /// <summary>
        /// Clips the block the reference places to a boundary, as AutoCAD's XCLIP New boundary does: the part of the block outside
        /// the boundary is no longer shown, and the part inside is. A SPATIAL_FILTER is written into the dictionary ACAD_FILTER of
        /// the reference's extension dictionary, each made as AutoCAD makes it, with the boundary as given, the matrix that carries
        /// the world into the clip coordinate system, and the inverse of the reference's placing as it stands now. A clip the
        /// reference has is replaced. The clip is on, with no clipping planes.
        /// </summary>
        /// <param name="boundary">The points of the boundary in the clip coordinate system: two for a rectangle, its opposite
        /// corners, three or more for a polygon, the last not repeating the first.</param>
        /// <param name="worldToClip">The transformation that carries a point of the world into the clip coordinate system, which
        /// is the user coordinate system current when a boundary is picked; the identity for the world's. It stands for a
        /// rotation and a shift, and the third row of its matrix, the clip system's Z axis, is written as the filter's normal.</param>
        /// <exception cref="ArgumentNullException">Thrown when the boundary or the transformation is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the boundary has fewer than two points or a coordinate that is not a
        /// finite number, or the transformation flattens space.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the reference is in no file, is erased, or is of a file of R12,
        /// which has no extension dictionaries.</exception>
        public void ClipTo(IReadOnlyList<GeoPoint2> boundary, GeoTransform3 worldToClip) =>
            ClipToBy(boundary, worldToClip, null);

        /// <summary>
        /// Clips the block as <see cref="ClipTo(IReadOnlyList{GeoPoint2}, GeoTransform3)"/> does, of an external reference by the
        /// base point its drawing has now: the boundary is kept in the drawing's own coordinates, so that it stands where it was
        /// picked when the drawing's base point is not the origin the host's block records (a drawing changed since the host was
        /// saved).
        /// </summary>
        /// <param name="boundary">The points of the boundary in the clip coordinate system.</param>
        /// <param name="worldToClip">The transformation that carries the world into the clip coordinate system.</param>
        /// <param name="xrefBase">The base point of the drawing an external reference names, as it stands at the insertion point
        /// now; null for the origin the block records, and for any other reference.</param>
        internal void ClipToBy(IReadOnlyList<GeoPoint2> boundary, GeoTransform3 worldToClip, GeoPoint3? xrefBase)
        {
            if (boundary == null)
            {
                throw new ArgumentNullException(nameof(boundary));
            }

            if (worldToClip == null)
            {
                throw new ArgumentNullException(nameof(worldToClip));
            }

            Guard.Argument(
                boundary.Count >= 2 && Guard.AreValid(boundary),
                nameof(boundary),
                "A clip boundary has two points, the corners of a rectangle, or three or more, of finite coordinates."
            );

            double[] clip = DxfSpatialFilter.Rows(worldToClip);
            Guard.Argument(
                DxfSpatialFilter.TryInvert(clip, out double[] fromClip),
                nameof(worldToClip),
                "The transformation into the clip coordinate system flattens space."
            );

            // The reference as it stands, the block's origin included: the clip keeps its boundary against the whole placing,
            // as AutoCAD 2021 does for every block.
            GeoTransform3 placing = BlockTransform;
            double[] placed = DxfSpatialFilter.Rows(placing);

            if (xrefBase.HasValue && BlockTableRecord != null && BlockTableRecord.IsFromExternalReference)
            {
                // The drawing's own coordinates, its base point at the insertion point: the point of them that the placing maps
                // the block's recorded origin to is the base point's.
                GeoPoint3 recorded = BlockTableRecord.Origin;
                GeoPoint3 shifted = placing.Transform(
                    new GeoPoint3(
                        recorded.X - xrefBase.Value.X,
                        recorded.Y - xrefBase.Value.Y,
                        recorded.Z - xrefBase.Value.Z
                    )
                );
                placed[3] = shifted.X;
                placed[7] = shifted.Y;
                placed[11] = shifted.Z;
            }

            DxfFile file = InFile("be clipped");
            Guard.Argument(
                DxfSpatialFilter.TryInvert(placed, out double[] inverse),
                nameof(worldToClip),
                "The reference is placed flat, which a clip cannot be kept against."
            );

            RemoveClip();
            CreateExtensionDictionary();
            var state = new DxfSpatialFilter.State
            {
                Points = new List<GeoPoint2>(boundary),
                Normal = new GeoVector3(clip[8], clip[9], clip[10]),
                Origin = new GeoPoint3(fromClip[3], fromClip[7], fromClip[11]),
                Inverse = inverse,
                Clip = clip,
            };
            DxfDBDictionary filters = ExtensionDictionary.Contains(FilterEntry)
                ? ExtensionDictionary.GetAt(FilterEntry) as DxfDBDictionary
                : null;

            if (filters == null)
            {
                DxfItem made = ExtensionDictionary.Add(FilterEntry, "DICTIONARY", b =>
                {
                    b.Group(100, "AcDbDictionary");
                    b.Group(280, "1");
                    b.Group(281, "1");
                });
                filters = (DxfDBDictionary)DxfDBObject.OfObject(made);
            }
            List<KeyValuePair<int, string>> groups = state.Groups();
            filters.Add(SpatialEntry, "SPATIAL_FILTER", b =>
            {
                b.Group(100, "AcDbFilter");
                b.Group(100, "AcDbSpatialFilter");

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }
            });

            // Listed and counted in CLASSES, as AutoCAD 2021 passes over every object of a class it counts 0.
            file.AddClass("SPATIAL_FILTER", "AcDbSpatialFilter", 0);
            file.CountClass("SPATIAL_FILTER");
        }

        /// <summary>
        /// Takes the clip boundary off the reference, as AutoCAD's XCLIP Delete does: its SPATIAL_FILTER erased, and the dictionary
        /// ACAD_FILTER with it where that holds nothing else. The extension dictionary stays, as AutoCAD leaves it. Nothing
        /// where the reference is not clipped.
        /// </summary>
        public void RemoveClip()
        {
            DxfDBDictionary extension = ExtensionDictionary;

            if (!(DxfDynamicProperties.Entry(extension, FilterEntry) is DxfDBDictionary filters))
            {
                return;
            }

            if (filters.Contains(SpatialEntry))
            {
                filters.Remove(SpatialEntry);
            }

            if (filters.Count == 0)
            {
                extension.Remove(FilterEntry);
            }
        }

        /// <summary>
        /// Gives a copy of a clipped reference, added to the reference's own drawing, the clip of the reference, as AutoCAD 2021's
        /// COPY keeps it: a clip is kept against the block, so that the copy shows the same part of it wherever it stands. The
        /// filter is copied as it is. Nothing is done where the copy is clipped already, or the reference is not.
        /// </summary>
        /// <param name="source">The reference copied.</param>
        internal void KeepClipOf(DxfBlockReference source)
        {
            if (
                !IsResident
                || !source.IsResident
                || source.Item.File != Item.File
                || !(DxfDynamicProperties.Entry(source.ExtensionDictionary, FilterEntry) is DxfDBDictionary from)
                || SpatialFilter != null
            )
            {
                return;
            }

            CreateExtensionDictionary();
            CopyEntry(ExtensionDictionary, FilterEntry, from);
        }

        /// <summary>
        /// What MIRROR writes an INSERT from, read before it is mirrored (<see cref="FinishMirror"/>): its own factors and angle,
        /// a MINSERT's spacings, and the factors and angle of each of its contexts, in their order.
        /// </summary>
        internal MirrorSource BeforeMirror()
        {
            var source = new MirrorSource(OwnScale(), GetDouble(50, 0.0) * (Math.PI / 180.0));

            if (this is DxfMInsertBlock array)
            {
                source.Columns = array.ColumnSpacing;
                source.Rows = array.RowSpacing;
            }

            ShownContexts held = Shown(out _);

            if (held != null)
            {
                foreach (DxfItem item in held.All)
                {
                    ContextGroups context = ContextGroups.Read(item, ContextCodes);
                    source.Contexts.Add(
                        new MirrorSource(
                            new GeoVector3(
                                context.Value(ScaledX, source.Scale.X),
                                context.Value(ScaledY, source.Scale.Y),
                                context.Value(ScaledZ, source.Scale.Z)
                            ),
                            context.Value(AtDegrees, GetDouble(50, 0.0)) * (Math.PI / 180.0)
                        )
                    );
                }
            }

            return source;
        }

        /// <summary>
        /// Writes the scale factors and angle of an INSERT that MIRROR has mirrored in the drawing's plane, as AutoCAD 2021's
        /// MIRROR writes them (probed in its console, mirror-insert GHMI1 and mirror-3 GHM3B), the block placed as before: its
        /// x factor turned the other way, its y and z as they were, and its angle that of its mirrored y axis less a quarter
        /// turn, from nought to a whole turn; each factor of 1 and an angle of nought left out. Its ATTRIBs are left where they
        /// are. A MINSERT's columns are spaced the other way, its rows as they were: 3 columns 15 apart and 2 rows 8 apart
        /// mirrored across a level line are written 41 of -1, 50 of 180, 44 of -15 and 45 of 8. An annotative one's record and
        /// each of its contexts are written alike, each from its own factors and angle: the context of 1:2 scaled by 2 and
        /// turned nought, mirrored across a level line, is written 41 of -2 and 50 of 180.
        /// </summary>
        /// <param name="before">The INSERT as it was before it was mirrored, as <see cref="BeforeMirror"/> read it.</param>
        /// <param name="mirror">The mirror.</param>
        internal void FinishMirror(MirrorSource before, GeoTransform3 mirror)
        {
            double degrees = DxfOcsTransform.WholeTurn(Mirrored(before.Turn, mirror));
            SetGroups(
                Join(
                    MirroredFactor(41, -before.Scale.X),
                    MirroredFactor(42, before.Scale.Y),
                    MirroredFactor(43, before.Scale.Z),
                    degrees == 0.0
                        ? (GetString(50) == null ? new KeyValuePair<int, string>[0] : new[] { Out(50) })
                        : new[] { new KeyValuePair<int, string>(50, Numbers.Exact(degrees)) }
                )
            );

            if (this is DxfMInsertBlock array)
            {
                array.ColumnSpacing = -before.Columns + 0.0;
                array.RowSpacing = before.Rows;
            }

            ShownContexts held = Shown(out _);

            if (held != null && held.All.Count == before.Contexts.Count)
            {
                var contexts = new List<KeyValuePair<ContextGroups, double[]>>(held.All.Count);

                for (int i = 0; i < held.All.Count; i++)
                {
                    ContextGroups context = ContextGroups.Read(held.All[i], ContextCodes);
                    double[] numbers = context.Copy();
                    MirrorSource was = before.Contexts[i];
                    numbers[ScaledX] = -was.Scale.X + 0.0;
                    numbers[ScaledY] = was.Scale.Y;
                    numbers[ScaledZ] = was.Scale.Z;
                    numbers[AtDegrees] = DxfOcsTransform.WholeTurn(Mirrored(was.Turn, mirror));
                    contexts.Add(new KeyValuePair<ContextGroups, double[]>(context, numbers));
                }

                WriteMoved(contexts);
            }

            KeyValuePair<int, string>[] MirroredFactor(int code, double value) =>
                value == 1.0
                    ? (GetString(code) == null ? new KeyValuePair<int, string>[0] : new[] { Out(code) })
                    : new[] { new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)) };

            KeyValuePair<int, string> Out(int code) => new KeyValuePair<int, string>(code, null);
        }

        /// <summary>The angle, in degrees, of the y axis of a turn in radians mirrored, less a quarter turn.</summary>
        private static double Mirrored(double turn, GeoTransform3 mirror)
        {
            GeoVector3 up = mirror.Transform(new GeoVector3(-Math.Sin(turn), Math.Cos(turn), 0.0));
            return (Math.Atan2(up.Y, up.X) * (180.0 / Math.PI)) - 90.0;
        }

        /// <summary>An INSERT, or one of its contexts, as it was before MIRROR mirrored it: its factors and angle, a MINSERT's spacings, and its contexts.</summary>
        internal sealed class MirrorSource
        {
            internal MirrorSource(GeoVector3 scale, double turn)
            {
                Scale = scale;
                Turn = turn;
            }

            /// <summary>The scale factors.</summary>
            internal GeoVector3 Scale { get; }

            /// <summary>The angle, in radians.</summary>
            internal double Turn { get; }

            /// <summary>A MINSERT's spacing of its columns (44); nought for an INSERT.</summary>
            internal double Columns { get; set; }

            /// <summary>A MINSERT's spacing of its rows (45); nought for an INSERT.</summary>
            internal double Rows { get; set; }

            /// <summary>The factors and angle of each context, in their order; none for an INSERT not annotative.</summary>
            internal List<MirrorSource> Contexts { get; } = new List<MirrorSource>();
        }

        [DxfType("INSERT")]
        internal static DxfEntity Create(DxfItem item) => IsArray(item) ? null : new DxfBlockReference(item);

        /// <summary>
        /// Whether an INSERT is an array, a MINSERT: its marker AcDbMInsertBlock, as AutoCAD 2021 read a MINSERT of one cell, or
        /// more than one column (70) or row (71), as a record of R12, which has no marker, says it.
        /// </summary>
        internal static bool IsArray(DxfItem item) => item.File.IsArrayInsert(item);

        /// <summary>
        /// Refuses a block of no drawing or another, a layout, one erased, or one that would make the block it is added to insert itself;
        /// and an ATTRIB of a text style the drawing has not, as a <see cref="DxfDBText"/> refuses one.
        /// </summary>
        internal override void Appending(DxfBlockTableRecord owner)
        {
            foreach (DxfAttributeReference attribute in Attributes())
            {
                CheckTextStyle(owner.File, Item.File.Origin, attribute.WrittenTextStyle, "entity");
            }

            // A copy of an INSERT of a block AutoCAD names itself (*U), from another drawing, takes a copy of that block as it is
            // added, as AutoCAD's deep clone does, rather than the block of its name there.
            DxfFile origin = Item.File.Origin;

            if (
                Item.OriginBlock != null
                && !Item.OriginBlock.Head.IsRemoved
                && origin != null
                && owner.File != null
                && origin != owner.File
                && Name.StartsWith("*", StringComparison.Ordinal)
            )
            {
                _record = null;
                DropEmbeddedBefore(owner);
                return;
            }

            DxfBlockTableRecord block =
                _record != null && string.Equals(_record.Name, Name, StringComparison.OrdinalIgnoreCase) ? _record
                : owner.File == null ? null
                : Resolve(owner.File, Name);

            // A copy of another drawing whose block this drawing has none of the name of brings that block, with the blocks it
            // inserts, as AutoCAD's WblockCloneObjects brings it; one of a name this drawing has places this drawing's own.
            if (
                block == null
                && Item.OriginBlock != null
                && !Item.OriginBlock.Head.IsRemoved
                && origin != null
                && owner.File != null
                && origin != owner.File
            )
            {
                _record = null;
                DropEmbeddedBefore(owner);
                return;
            }

            // An INSERT of a block its own drawing has not, copied by DxfDatabase.Insert, comes as it is, naming it, as AutoCAD's
            // Insert copies it, placing nothing.
            if (
                block == null
                && owner.File != null
                && owner.File.CopiesDangling
                && origin != null
                && origin != owner.File
                && Item.OriginBlock == null
            )
            {
                _record = null;
                DropEmbeddedBefore(owner);
                return;
            }

            if (block == null)
            {
                throw new ArgumentException("The drawing has no block " + Name + " for the INSERT to place.", "entity");
            }

            CheckBlock(block, "entity");

            if (block.File != owner.File)
            {
                throw new ArgumentException(
                    "The block " + block.Name + " is of another drawing than the block the INSERT is added to.",
                    "entity"
                );
            }

            // A block no INSERT of the drawing names is held by no block, so that the block it is to insert cannot reach it: the
            // walk down the blocks that one inserts is not needed, as each INSERT of a block built from the bottom up finds once
            // the names the INSERTs give are kept, from the first walk of more than LongWalk blocks on.
            if (
                !owner.IsLayout
                && (
                    string.Equals(block.Name, owner.Name, StringComparison.OrdinalIgnoreCase)
                    || !owner.File.InsertsNone(owner.Name)
                )
            )
            {
                bool round = Inserts(block, owner, owner.File.Roundless, out int walked);

                if (walked > LongWalk)
                {
                    owner.File.KeepInsertNames();
                }

                if (round)
                {
                    throw new ArgumentException(
                        "The INSERT of " + block.Name + " would make the block " + owner.Name + " insert itself.",
                        "entity"
                    );
                }
            }

            _record = block;
            DropEmbeddedBefore(owner);
        }

        /// <summary>A drawing older than R2000 (AC1015) has no MTEXT embedded in an ATTRIB: its text's part keeps the words of its group 1.</summary>
        private void DropEmbeddedBefore(DxfBlockTableRecord owner)
        {
            if (owner.File != null && !owner.File.Supports(1015))
            {
                foreach (DxfAttributeReference attribute in Attributes())
                {
                    attribute.DropEmbedded();
                }
            }
        }

        /// <inheritdoc/>
        private protected override IReadOnlyList<int> GroupOrder => Order;

        /// <summary>The groups a transformation gives the array of a MINSERT, by how far it stretches the turned x and y axes (the y below nought where mirrored): none for an INSERT.</summary>
        private protected virtual KeyValuePair<int, string>[] ArrayGroups(double xStretch, double yStretch) =>
            new KeyValuePair<int, string>[0];

        /// <summary>How many cells the INSERT places its block in: 1, a MINSERT's columns by its rows.</summary>
        private protected virtual int CellCount => 1;

        /// <summary>The entities of the block placed where the INSERT puts its first cell, as <see cref="Explode"/> gives those of an INSERT.</summary>
        private protected IReadOnlyList<DxfEntity> FirstCell(bool intoSpace = false) =>
            Parts(Item.File, 0, intoSpace: intoSpace).AsReadOnly();

        // The parts of an INSERT of a space are meant for that space: its attribute definitions are placed for it first.
        private bool IntoSpace => IsResident && Owner is DxfBlockTableRecord { IsLayout: true };

        /// <summary>
        /// The entities <see cref="Explode"/> gives of an INSERT, but only of those entities of its block that a test keeps, so
        /// that the others are neither copied nor moved. The test is given each entity as the block holds it, in the block's
        /// coordinates, and the transformation that places the block (the first cell's, where a MINSERT has many: the other
        /// cells are not placed). What is kept is placed as <see cref="Explode"/> places it, and comes in the order it has there.
        /// The count that refuses a nest of more than <see cref="DxfReadOptions.MaxPlacedEntities"/> entities counts the entities
        /// of the block, the ones the test leaves out too, as <see cref="Explode"/> counts them.
        /// A block of 20 000 lines of which the test keeps 12 gives those 12 lines, each as
        /// <see cref="Explode"/> gives it among the 20 000.
        /// </summary>
        internal IReadOnlyList<DxfEntity> ExplodeKeeping(
            Func<DxfEntity, GeoTransform3, bool> keep,
            bool intoSpace = false
        )
        {
            if (keep == null)
            {
                throw new ArgumentNullException(nameof(keep));
            }

            return Parts(Item.File, 0, keep, intoSpace: intoSpace).AsReadOnly();
        }

        /// <summary>
        /// What exploding would leave out, counted by DXF name, in the block and in the blocks of it that are exploded in their
        /// turn: what the library cannot place as the INSERT places its block, an entity it does not read, such as a
        /// MESH or a 3DSOLID of a DXF, an MLINE with no style, a REGION or an OLE2FRAME turned or scaled so that it cannot be
        /// moved, a MULTILEADER or an ACAD_TABLE under a placing it does not hold; and the entities of a DWG kept as it held
        /// them. An INSERT that stays one keeps what its block has. An entity that makes nothing for having nothing to show, as
        /// an empty TEXT, is not counted. Empty where exploding loses nothing. An explode is made and thrown away where the
        /// block, or one it places, holds anything that could be lost. A test given leaves out of the count the entities of the
        /// block it turns down, as <see cref="ExplodeKeeping"/> leaves them out of the pieces.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown as <see cref="Explode"/> throws it.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="Explode"/> throws it.</exception>
        internal SortedDictionary<string, int> LostByExplode(Func<DxfEntity, GeoTransform3, bool> keep = null)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);

            if (!MayLose(TryBlockToExplode(Item.File), new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            {
                return counts;
            }

            var lost = new List<string>();
            Parts(Item.File, 0, keep, lost);

            foreach (string name in lost)
            {
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }

            return counts;
        }

        // What an explode can leave out where it cannot place it: what the library does not read, and what it reads but cannot
        // move under every placing.
        private static bool CanBeLost(DxfEntity entity) =>
            entity is DxfUnknownEntity
            || entity is DxfOle2Frame
            || entity is DxfMLeader
            || entity is DxfTable
            || entity is DxfHelix;

        // Whether the block, or one it places, holds what an explode can leave out.
        private static bool MayLose(DxfBlockTableRecord block, HashSet<string> seen)
        {
            if (block == null || !seen.Add(block.Name))
            {
                return false;
            }

            if (block.Item.File.UnreadEntityNames(block.Handle) != null)
            {
                return true;
            }

            foreach (DxfEntity entity in block)
            {
                if (
                    CanBeLost(entity)
                    || entity is DxfBlockReference nested && MayLose(nested.TryBlockToExplode(nested.Item.File), seen)
                )
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The entities of the block placed in every cell the INSERT has, as a box is measured round them: those of its one cell, a MINSERT's of each.</summary>
        private protected virtual IReadOnlyList<DxfEntity> EveryCell() => FirstCell();

        /// <summary>How many cells the INSERT places its block in, without 32-bit overflow.</summary>
        internal long SafeCellCount =>
            this is DxfMInsertBlock array ? (long)Math.Max(1, (int)array.Columns) * Math.Max(1, (int)array.Rows) : 1L;

        /// <summary>Internal bridge to <see cref="CellShifts"/> for block-point caching without changing public API.</summary>
        internal IEnumerable<GeoVector3> InternalCellShifts(bool firstCell) => CellShifts(firstCell);

        /// <summary>The translation of each cell the INSERT places its block in: zero for an INSERT, each row and column for a MINSERT.</summary>
        private protected virtual IEnumerable<GeoVector3> CellShifts(bool firstCell)
        {
            yield return GeoVector3.Zero;
        }

        /// <summary>The shifts of the cells that bound all of them: those of <see cref="CellShifts"/>, of a MINSERT its corners.</summary>
        private protected virtual IEnumerable<GeoVector3> CornerShifts(bool firstCell) => CellShifts(firstCell);

        /// <summary>The millimetres in a unit of <c>$INSUNITS</c>, as the reader takes them; nought for none, or a number the DXF reference does not list.</summary>
        private static double Millimetres(int units)
        {
            const double SurveyFoot = 1200.0 / 3937.0 * 1000.0;

            switch (units)
            {
                case 1:
                    return 25.4;
                case 2:
                    return 304.8;
                case 3:
                    return 1609344.0;
                case 4:
                    return 1.0;
                case 5:
                    return 10.0;
                case 6:
                    return 1000.0;
                case 7:
                    return 1E6;
                case 8:
                    return 2.54E-5;
                case 9:
                    return 0.0254;
                case 10:
                    return 914.4;
                case 11:
                    return 1E-7;
                case 12:
                    return 1E-6;
                case 13:
                    return 1E-3;
                case 14:
                    return 100.0;
                case 15:
                    return 1E4;
                case 16:
                    return 1E5;
                case 17:
                    return 1E12;
                case 18:
                    return 1.495978707E14;
                case 19:
                    return 9.4607304725808E18;
                case 20:
                    return 3.0856775814913673E19;
                case 21:
                    return SurveyFoot;
                case 22:
                    return SurveyFoot / 12.0;
                case 23:
                    return SurveyFoot * 3.0;
                case 24:
                    return SurveyFoot * 5280.0;
                default:
                    return 0.0;
            }
        }

        /// <summary>
        /// Grows a box by what an INSERT explodes into, each entity moved by a transformation, an INSERT among them measured in
        /// its turn; one of a block already being measured further out refused, as the block would insert itself. The INSERTs
        /// being measured are held on a stack of their own rather than the thread's, each with the name of its block, so that
        /// 3 000 blocks nested one inside the next are measured as one is.
        /// </summary>
        private static void Measure(
            DxfBlockReference insert,
            GeoTransform3 transform,
            Walk walk,
            bool firstCell,
            int pdmode,
            double pdsize,
            ref double[] box
        )
        {
            bool symbolPoints = DxfDBPoint.NeedsSymbolExtents(pdmode, pdsize);
            IReadOnlyList<DxfEntity> first = firstCell ? insert.FirstCell() : insert.EveryCell();
            walk.Spend(first.Count);
            var nesting = new Stack<KeyValuePair<IEnumerator<DxfEntity>, string>>();
            nesting.Push(new KeyValuePair<IEnumerator<DxfEntity>, string>(first.GetEnumerator(), null));

            while (nesting.Count > 0)
            {
                KeyValuePair<IEnumerator<DxfEntity>, string> measuring = nesting.Peek();

                if (!measuring.Key.MoveNext())
                {
                    nesting.Pop();

                    if (measuring.Value != null)
                    {
                        walk.Path.Remove(measuring.Value);
                    }

                    continue;
                }

                DxfEntity part = measuring.Key.Current;

                if (part is DxfBlockReference nested)
                {
                    string name = nested.BlockToExplode(nested.Item.File).Name;

                    if (!walk.Path.Add(name))
                    {
                        throw new ArgumentException(
                            "The INSERT of " + name + " would make the block " + name + " insert itself."
                        );
                    }

                    IReadOnlyList<DxfEntity> parts = nested.EveryCell();
                    walk.Spend(parts.Count);
                    nesting.Push(new KeyValuePair<IEnumerator<DxfEntity>, string>(parts.GetEnumerator(), name));
                    continue;
                }

                if (symbolPoints && part is DxfDBPoint)
                {
                    // Measured below from the raw block POINTs with the full composite insert transform so scale is preserved.
                    continue;
                }

                if (!DxfOcsTransform.IsIdentity(transform))
                {
                    part.TransformBy(transform);
                }

                GeoAabb3 extents;

                try
                {
                    extents = part.GeometricExtents;
                }
                catch (InvalidOperationException)
                {
                    // An entity with no shape the library reads, as an ATTDEF, has no extents.
                    continue;
                }

                GrowBox(ref box, extents);
            }

            if (symbolPoints)
            {
                MeasurePoints(insert, transform, firstCell, pdmode, pdsize, ref box);
            }
        }

        private static void GrowBox(ref double[] box, GeoAabb3 extents)
        {
            if (box == null)
            {
                box = new[]
                {
                    extents.Min.X,
                    extents.Min.Y,
                    extents.Min.Z,
                    extents.Max.X,
                    extents.Max.Y,
                    extents.Max.Z,
                };
                return;
            }

            box[0] = Math.Min(box[0], extents.Min.X);
            box[1] = Math.Min(box[1], extents.Min.Y);
            box[2] = Math.Min(box[2], extents.Min.Z);
            box[3] = Math.Max(box[3], extents.Max.X);
            box[4] = Math.Max(box[4], extents.Max.Y);
            box[5] = Math.Max(box[5], extents.Max.Z);
        }

        private static void GrowBox(ref double[] box, double[] part)
        {
            if (box == null)
            {
                box = (double[])part.Clone();
                return;
            }

            box[0] = Math.Min(box[0], part[0]);
            box[1] = Math.Min(box[1], part[1]);
            box[2] = Math.Min(box[2], part[2]);
            box[3] = Math.Max(box[3], part[3]);
            box[4] = Math.Max(box[4], part[4]);
            box[5] = Math.Max(box[5], part[5]);
        }

        private static void AddPointsWithTransform(
            DxfBlockTableRecord.BlockPoint[] points,
            GeoTransform3 cellTransform,
            int pdmode,
            double pdsize,
            ref double[] box
        )
        {
            for (int i = 0; i < points.Length; i++)
            {
                GeoTransform3 total =
                    points[i].LocalTransform == null ? cellTransform : cellTransform * points[i].LocalTransform;

                if (DxfDBPoint.TryExtents(in points[i].Point, pdmode, pdsize, total, out GeoAabb3 extents))
                {
                    GrowBox(ref box, extents);
                }
            }
        }

        private static void AddPointSymbols(
            DxfInsert dxfInsert,
            GeoPoint3 blockOrigin,
            DxfBlockTableRecord.BlockPoint[] points,
            int pdmode,
            double pdsize,
            ref double[] box
        )
        {
            GeoTransform3 placing = BuildPlacement(
                dxfInsert.Position,
                dxfInsert.Normal,
                dxfInsert.Rotation,
                dxfInsert.ScaleX,
                dxfInsert.ScaleY,
                dxfInsert.ScaleZ,
                blockOrigin
            );
            int columns = Math.Max(1, dxfInsert.Columns);
            int rows = Math.Max(1, dxfInsert.Rows);

            if (columns == 1 && rows == 1)
            {
                AddPointsWithTransform(points, placing, pdmode, pdsize, ref box);
                return;
            }

            OcsAxes(dxfInsert.Normal, out GeoVector3 u, out GeoVector3 v);
            double cos = Math.Cos(dxfInsert.Rotation);
            double sin = Math.Sin(dxfInsert.Rotation);
            GeoVector3 along = u.Multiply(cos).Add(v.Multiply(sin));
            GeoVector3 across = v.Multiply(cos).Subtract(u.Multiply(sin));

            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    GeoTransform3 cell =
                        row == 0 && column == 0
                            ? placing
                            : GeoTransform3.Translation(
                                along
                                    .Multiply(column * dxfInsert.ColumnSpacing)
                                    .Add(across.Multiply(row * dxfInsert.RowSpacing))
                            ) * placing;
                    AddPointsWithTransform(points, cell, pdmode, pdsize, ref box);
                }
            }
        }

        /// <summary>
        /// Adds the cached <see cref="DxfDBPoint"/> boxes inside an INSERT (and nested INSERTs / MINSERT cells) carrying the
        /// full composite placement transform so <c>$PDSIZE</c> symbols scale with the INSERT and <c>$PDMODE = 1</c> skips
        /// without throwing.
        /// </summary>
        private static void MeasurePoints(
            DxfBlockReference root,
            GeoTransform3 outerTransform,
            bool firstCell,
            int pdmode,
            double pdsize,
            ref double[] box
        )
        {
            DxfBlockTableRecord block = root.TryBlockToExplode(root.Item.File);

            if (block == null || block.IsLayout || block.IsFromExternalReference)
            {
                return;
            }

            DxfBlockTableRecord.BlockPointSet points = block.GetPointSet(root.Item.File);

            if (points.Items.Length == 0 || (DxfDBPoint.IsModeOneInvisible(pdmode) && !points.HasDefpoints))
            {
                return;
            }

            GeoTransform3 placing = root.PlacedFrom(block.Origin);
            bool outerIdentity = DxfOcsTransform.IsIdentity(outerTransform);

            foreach (GeoVector3 shift in root.CellShifts(firstCell))
            {
                GeoTransform3 cell =
                    shift.X == 0.0 && shift.Y == 0.0 && shift.Z == 0.0
                        ? (outerIdentity ? placing : outerTransform * placing)
                        : (
                            outerIdentity
                                ? GeoTransform3.Translation(shift) * placing
                                : outerTransform * GeoTransform3.Translation(shift) * placing
                        );
                AddPointsWithTransform(points.Items, cell, pdmode, pdsize, ref box);
            }
        }

        /// <summary>
        /// The dynamic block the INSERT places, as ezdxf's <c>get_dynamic_block_definition</c> finds it: its own block where its
        /// BLOCK_RECORD has the extended data AcDbDynamicBlockGUID or an evaluation graph, else the block whose BLOCK_RECORD the
        /// extended data AcDbBlockRepBTag of its block names by handle (1005), that block then the anonymous one; null for
        /// neither. The block found need not be dynamic: AutoCAD 2021 named DYNB, of a GUID and no graph, the dynamic block of
        /// an INSERT of its anonymous copy, which it read as not dynamic (plugin D26b).
        /// </summary>
        private DxfBlockTableRecord Dynamic(out DxfBlockTableRecord anonymous)
        {
            anonymous = null;
            DxfBlockTableRecord block = BlockTableRecord;

            if (block?.File == null || block.Item == null)
            {
                return null;
            }

            if (block.KeepsDynamicData)
            {
                return block;
            }

            string handle = null;

            foreach (DxfTypedValue group in block.GetXDataForApplication("AcDbBlockRepBTag") ?? new DxfTypedValue[0])
            {
                if (group.TypeCode == 1005)
                {
                    handle = group.Value?.Trim();
                    break;
                }
            }

            if (string.IsNullOrEmpty(handle))
            {
                return null;
            }

            // The block record of the handle found through the block table, which reads them by handle once, rather than by
            // reading every record of the table for each INSERT.
            DxfItem found = block.File.Database?.BlockTable.ByHandle(handle)?.Item;

            if (found != null && found.Type == "BLOCK_RECORD")
            {
                DxfBlockTableRecord dynamic = Resolve(
                    block.File,
                    DxfReader.NameOf(found.File.ValueOf(found, 2) ?? string.Empty)
                );
                anonymous = dynamic == null ? null : block;
                return dynamic;
            }

            foreach (DxfItem item in block.File.TableItems("BLOCK_RECORD"))
            {
                if (DxfDatabase.SameHandle(item.Handle, handle))
                {
                    DxfBlockTableRecord dynamic = Resolve(
                        block.File,
                        DxfReader.NameOf(item.File.ValueOf(item, 2) ?? string.Empty)
                    );
                    anonymous = dynamic == null ? null : block;
                    return dynamic;
                }
            }

            return null;
        }

        /// <summary>The group that sets a scale factor, none where it is the one read, to the bit.</summary>
        private protected static KeyValuePair<int, string>[] Factor(int code, double value, double now) =>
            Same(value, now)
                ? new KeyValuePair<int, string>[0]
                : new[] { new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)) };

        /// <summary>
        /// The INSERT of a system carried by a transformation, as ezdxf's <c>InsertCoordinateSystem.transform</c> carries it, but
        /// judged on the block's own axes, turned by the INSERT's rotation: its point in the system of the new normal, its scale
        /// factors and its angle in degrees; and how far the turned x and y axes are stretched, the y's below nought where it
        /// comes out mirrored, for the spacing of a MINSERT. Refused where those axes come out no longer square, which an INSERT
        /// does not hold: a turned INSERT stretched unlike along the world's axes. Where it is <paramref name="exploded"/> out
        /// of an INSERT scaled unevenly, its factors along x and y come out positive.
        /// </summary>
        private static GeoPoint3 System(
            GeoPoint3 insert,
            GeoVector3 scaleNow,
            double degreesNow,
            GeoVector3 normalNow,
            GeoTransform3 transform,
            string parameter,
            bool exploded,
            out GeoVector3 scale,
            out double degrees,
            out GeoVector3 normal,
            out double xStretch,
            out double yStretch
        )
        {
            const double Tol = 1E-9;
            var axes = new DxfOcsTransform.Axes(normalNow);
            GeoVector3 alongX = axes.X;
            GeoVector3 alongY = axes.Y;

            if (degreesNow != 0.0)
            {
                double turn = degreesNow * (Math.PI / 180.0);
                double cos = Math.Cos(turn);
                double sin = Math.Sin(turn);
                alongX = axes.X.Multiply(cos).Add(axes.Y.Multiply(sin));
                alongY = axes.Y.Multiply(cos).Subtract(axes.X.Multiply(sin));
            }

            GeoVector3 ux = transform.Transform(alongX);
            GeoVector3 uy = transform.Transform(alongY);
            GeoVector3 uz = transform.Transform(axes.Z);
            xStretch = ux.Length;
            yStretch = uy.Length;
            double xScale = ux.Length * scaleNow.X;
            double yScale = uy.Length * scaleNow.Y;
            double zScale = uz.Length * scaleNow.Z;

            if (
                !(ux.Length > 0.0)
                || !(uy.Length > 0.0)
                || !(uz.Length > 0.0)
                || !ux.IsValid
                || !uy.IsValid
                || !uz.IsValid
            )
            {
                throw new ArgumentException("The transformation flattens the INSERT.", parameter);
            }

            ux = DxfOcsTransform.Normalized(ux);
            uy = DxfOcsTransform.Normalized(uy);
            uz = DxfOcsTransform.Normalized(uz);

            if (
                Math.Abs(ux.DotProduct(uz)) > Tol
                || Math.Abs(ux.DotProduct(uy)) > Tol
                || Math.Abs(uz.DotProduct(uy)) > Tol
            )
            {
                throw new ArgumentException(
                    "The transformation would shear the INSERT: its axes would no longer be square, which an INSERT does not hold.",
                    parameter
                );
            }

            GeoVector3 expected = DxfOcsTransform.Cross(uz, ux);
            double halfTurn = 0.0;

            // Scaled unevenly, as by EXPLODE of a block of the factors (2, 1, 1), the factors along x and y are written
            // positive, whatever they were, the normal the one their images turn about and the factor along z signed by it, as
            // AutoCAD 2021 writes it (probe G20: 37 nestings under an uneven INSERT); the array's spacings turn with x and y.
            if (exploded && !DxfOcsTransform.IsUniform3D(transform))
            {
                if (xScale < 0.0)
                {
                    ux = ux.Multiply(-1.0);
                    xScale = -xScale;
                    xStretch = -xStretch;
                    halfTurn = 180.0;
                }

                if (yScale < 0.0)
                {
                    uy = uy.Multiply(-1.0);
                    yScale = -yScale;
                    yStretch = -yStretch;
                }

                GeoVector3 about = DxfOcsTransform.Normalized(DxfOcsTransform.Cross(ux, uy));
                zScale = about.DotProduct(uz) < 0.0 ? -zScale : zScale;
                uz = about;
            }
            // A mirror turns the factor along x round and keeps the sign of the one along y, the angle half a turn on, as
            // AutoCAD 2021's MIRROR, MIRROR3D and EXPLODE write it (probe G20: 60 nestings, and a MINSERT, whose column spacing
            // is turned round with x).
            else if (!Close(expected.X, uy.X) || !Close(expected.Y, uy.Y) || !Close(expected.Z, uy.Z))
            {
                xScale = -xScale;
                xStretch = -xStretch;
                halfTurn = 180.0;
            }

            var ocs = new DxfOcsTransform(normalNow, uz, transform);
            scale = new GeoVector3(xScale, yScale, zScale);
            degrees = DxfOcsTransform.WholeTurn(ocs.TransformDegrees(degreesNow) + halfTurn);
            normal = uz;
            return ocs.TransformVertex(insert);

            bool Close(double a, double b) =>
                Math.Abs(a - b) <= Math.Max(1E-9 * Math.Max(Math.Abs(a), Math.Abs(b)), Tol);
        }

        /// <summary>The block of a name of a file: the record the block table gives for it; null where the file has none.</summary>
        private static DxfBlockTableRecord Resolve(DxfFile file, string name)
        {
            if (!file.Blocks.TryGetValue(name, out DxfFileBlock block))
            {
                return null;
            }

            if (block.Items.Record != null)
            {
                return block.Items.Record;
            }

            DxfItem record = null;

            foreach (DxfItem item in file.TableItems("BLOCK_RECORD"))
            {
                if (
                    string.Equals(
                        DxfReader.NameOf(item.File.ValueOf(item, 2) ?? string.Empty),
                        block.Name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    record = item;
                    break;
                }
            }

            return record?.Wrapper as DxfBlockTableRecord ?? new DxfBlockTableRecord(file, record, block);
        }

        /// <summary>
        /// Whether a block, or a block it inserts at any depth, is a given one: each block walked once, depth first in the order
        /// of its entities, on a stack of its own rather than the thread's, so that 3 000 blocks nested one inside the next are
        /// walked as one is. Given the blocks found before to insert none merged (<see cref="DxfFile.Roundless"/>, while
        /// another drawing's blocks are merged into this one, the owner one of them), those are passed over, and each block
        /// walked whole that inserts none of the owner's name joins them, where no INSERT of it or of a block it inserts names
        /// a block the drawing has not, nor one erased, which a block merged later could stand for.
        /// </summary>
        private static bool Inserts(
            DxfBlockTableRecord block,
            DxfBlockTableRecord owner,
            HashSet<DxfBlockTableRecord> roundless,
            out int walked
        )
        {
            walked = 0;
            string wanted = owner.Name;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var path = new Stack<Walking>();
            DxfBlockTableRecord next = block;

            try
            {
                while (true)
                {
                    if (next != null)
                    {
                        string name = next.Name;

                        if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }

                        if (roundless == null || !roundless.Contains(next))
                        {
                            if (seen.Add(name))
                            {
                                path.Push(new Walking(next));
                                walked++;
                            }
                            else if (path.Count > 0)
                            {
                                // Met before on this walk: still being walked, a round of this drawing, or walked not whole.
                                path.Peek().Whole = false;
                            }
                        }

                        next = null;
                    }

                    if (path.Count == 0)
                    {
                        return false;
                    }

                    Walking top = path.Peek();

                    if (!top.Entities.MoveNext())
                    {
                        path.Pop().Entities.Dispose();

                        if (roundless != null && top.Whole && !top.Block.Gone)
                        {
                            roundless.Add(top.Block);
                        }
                        else if (path.Count > 0)
                        {
                            path.Peek().Whole = false;
                        }

                        continue;
                    }

                    if (top.Entities.Current is DxfBlockReference reference)
                    {
                        next = reference.BlockTableRecord;
                        top.Whole &= next != null;
                    }
                }
            }
            finally
            {
                while (path.Count > 0)
                {
                    path.Pop().Entities.Dispose();
                }
            }
        }

        // How many blocks a walk for a round goes down before the names the INSERTs of the drawing give are kept, which a drawing
        // reads whole: a few dozen blocks walked cost less than one reading of a drawing of 20 000 INSERTs.
        private const int LongWalk = 64;

        /// <summary>A block on the path of <see cref="Inserts"/>: its entities as far as walked, and whether all it inserts was found to insert none merged.</summary>
        private sealed class Walking
        {
            internal Walking(DxfBlockTableRecord block)
            {
                Block = block;
                Entities = block.GetEnumerator();
            }

            internal DxfBlockTableRecord Block { get; }

            internal IEnumerator<DxfEntity> Entities { get; }

            internal bool Whole { get; set; } = true;
        }

        private static void CheckBlock(DxfBlockTableRecord block, string parameter)
        {
            if (block.File == null)
            {
                throw new ArgumentException(
                    "The block " + block.Name + " is in no drawing: add it to a block table first.",
                    parameter
                );
            }

            if (block.IsLayout)
            {
                throw new ArgumentException(
                    "The block " + block.Name + " is a layout, which an INSERT does not place.",
                    parameter
                );
            }

            // An erased block is no longer of the drawing, as one of a name it has not.
            if (block.Gone)
            {
                throw new ArgumentException(
                    "The drawing has no block " + block.Name + " for the INSERT to place: it was erased.",
                    parameter
                );
            }
        }

        private static void CheckPoint(GeoPoint3 value)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }
        }

        private static bool SamePoint(GeoPoint3 a, GeoPoint3 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

        private static IEnumerable<DxfTypedValue> Groups(
            string marker,
            GeoPoint3 position,
            DxfBlockTableRecord block,
            IEnumerable<DxfTypedValue> array
        )
        {
            CheckPoint(position);

            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(100, marker),
                new DxfTypedValue(2, block == null ? string.Empty : CheckedName(block)),
                new DxfTypedValue(10, Numbers.Exact(position.X + 0.0)),
                new DxfTypedValue(20, Numbers.Exact(position.Y + 0.0)),
                new DxfTypedValue(30, Numbers.Exact(position.Z + 0.0)),
            };

            if (array != null)
            {
                groups.AddRange(array);
            }

            return groups;
        }

        private static string CheckedName(DxfBlockTableRecord block)
        {
            if (block.IsLayout)
            {
                throw new ArgumentException(
                    "The block " + block.Name + " is a layout, which an INSERT does not place.",
                    "blockTableRecord"
                );
            }

            return block.Name;
        }

        /// <summary>The placing of the block's axes, without its move: scaled, turned and stood in the plane of the normal.</summary>
        private GeoTransform3 Placing()
        {
            GeoVector3 normal = Normal;
            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            GeoVector3 scale = ScaleFactors;
            double angle = Rotation;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            GeoVector3 x = u.Multiply(cos).Add(v.Multiply(sin)).Multiply(scale.X);
            GeoVector3 y = v.Multiply(cos).Subtract(u.Multiply(sin)).Multiply(scale.Y);
            GeoVector3 z = normal.Multiply(scale.Z);
            return new GeoTransform3(
                new double[,]
                {
                    { x.X, y.X, z.X, 0.0 },
                    { x.Y, y.Y, z.Y, 0.0 },
                    { x.Z, y.Z, z.Z, 0.0 },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
        }

        /// <summary>The placing of the block with its move to the insertion point, its origin left out.</summary>
        private GeoTransform3 Placement()
        {
            GeoTransform3 placing = Placing();
            GeoPoint3 at = Position;
            return new GeoTransform3(
                new double[,]
                {
                    { placing[0, 0], placing[0, 1], placing[0, 2], at.X },
                    { placing[1, 0], placing[1, 1], placing[1, 2], at.Y },
                    { placing[2, 0], placing[2, 1], placing[2, 2], at.Z },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
        }

        /// <summary>Writes groups of the INSERT's placing at once, and carries its ATTRIBs by the change of placing.</summary>
        private void Place(params KeyValuePair<int, string>[] groups) => Place(groups, null);

        /// <summary>Writes groups of the INSERT's placing, and its contexts by the action given, and carries its ATTRIBs by the change of placing.</summary>
        private void Place(KeyValuePair<int, string>[] groups, Action contexts)
        {
            if (groups.Length == 0 && contexts == null)
            {
                return;
            }

            IReadOnlyList<DxfAttributeReference> attributes = Attributes();
            GeoTransform3 before = attributes.Count > 0 ? Placement() : null;

            if (groups.Length > 0)
            {
                SetGroups(groups);
            }

            contexts?.Invoke();

            if (_leaveAttributes || before == null || !before.TryGetInverse(out GeoTransform3 undo, Tolerance.Default))
            {
                return;
            }

            Carry(attributes, Placement().Multiply(undo));
        }

        /// <summary>
        /// Moves the INSERT out of one whose three axes are not scaled alike, or that is mirrored, as AutoCAD 2021's EXPLODE
        /// does: under an uneven scale its factors along x and y written positive, and where
        /// <paramref name="readableAttributes"/> is true its ATTRIBs moved as texts exploded out of it, so that those of a
        /// mirrored one stay readable.
        /// </summary>
        internal void ExplodeBy(GeoTransform3 transform, bool readableAttributes)
        {
            _exploding = true;
            _readableAttributes = readableAttributes;

            try
            {
                TransformBy(transform);
            }
            finally
            {
                _exploding = false;
            }
        }

        // Set while a change asks for the ATTRIBs to be left where they are.
        private bool _leaveAttributes;

        /// <summary>
        /// Runs a change of where the INSERT stands with its ATTRIBs left as they are, as AutoCAD's properties leave them:
        /// <see cref="Position"/>, <see cref="Rotation"/>, <see cref="ScaleFactors"/>, <see cref="Normal"/> and
        /// <see cref="BlockTransform"/> set inside it move the block alone, and ATTSYNC, or <see cref="DxfEntity.TransformBy"/>
        /// outside it, is what moves the ATTRIBs. An annotative INSERT writes its contexts as it does outside it, the ATTRIBs'
        /// left. <c>insert.LeaveAttributes(() => insert.Position = new GeoPoint3(400, 10, 0));</c> moves the block of an ATTRIB
        /// at (351, 102, 0), which stays there.
        /// </summary>
        /// <param name="change">The change.</param>
        /// <exception cref="ArgumentNullException">Thrown when the change is null.</exception>
        public void LeaveAttributes(Action change)
        {
            if (change == null)
            {
                throw new ArgumentNullException(nameof(change));
            }

            bool was = _leaveAttributes;
            _leaveAttributes = true;

            try
            {
                change();
            }
            finally
            {
                _leaveAttributes = was;
            }
        }

        /// <summary>
        /// Moves the ATTRIBs by a transformation, all in one writing of the INSERT; one whose groups would land in the wrong
        /// part of its record, as an ATTRIB with an embedded MTEXT may, is moved alone. The contexts of an annotative one are
        /// carried with it, before its record is written.
        /// </summary>
        private void Carry(IReadOnlyList<DxfAttributeReference> attributes, GeoTransform3 transform)
        {
            var records = new List<KeyValuePair<int, KeyValuePair<int, string>[]>>(attributes.Count);
            var apart = new List<DxfAttributeReference>();

            foreach (DxfAttributeReference attribute in attributes)
            {
                if (_exploding && _readableAttributes)
                {
                    attribute.ExplodeBy(transform);
                    continue;
                }

                KeyValuePair<int, string>[] groups = attribute.CarriedGroups(transform);

                if (groups == null)
                {
                    apart.Add(attribute);
                    continue;
                }

                attribute.CarryContexts(transform);

                if (groups.Length > 0)
                {
                    records.Add(new KeyValuePair<int, KeyValuePair<int, string>[]>(attribute.Record, groups));
                }
            }

            if (records.Count > 0)
            {
                SetGroupsAtMany(records, DxfAttributeReference.AttributeOrder);
            }

            foreach (DxfAttributeReference attribute in apart)
            {
                attribute.TransformBy(transform);
            }
        }

        /// <summary>
        /// The entities of the INSERT's block placed where it puts them, its ATTDEFs among them, as <see cref="Explode"/> gives
        /// them: its block found in a file where the INSERT is a copy in none.
        /// </summary>
        private List<DxfEntity> Parts(
            DxfFile file,
            int depth,
            Func<DxfEntity, GeoTransform3, bool> keep = null,
            List<string> lost = null,
            bool intoSpace = false
        )
        {
            DxfBlockTableRecord block = BlockToExplode(file);
            var parts = new List<DxfEntity>();
            List<DxfEntity> entities = block.ToList();
            int left = LeaveBorders(entities);

            if (keep != null)
            {
                GeoTransform3 placing = PlacedFrom(block.Origin);
                int all = entities.Count;
                entities.RemoveAll(entity => !keep(entity, placing));
                left += all - entities.Count;
            }

            Walk walk = depth == 0 ? new Walk(Name, block.Name) : null;

            // The entities a test left out count as the block holds them, so that a nest the bound refuses is refused as it is by Explode.
            walk?.Spend(left);
            lost?.AddRange(block.Item.File.UnreadEntityNames(block.Handle) ?? new List<string>());
            PlaceParts(entities, block.Origin, file ?? block.File, depth, parts, walk, lost, intoSpace);
            return parts;
        }

        /// <summary>
        /// Takes out the border polylines that the framed MTEXTs among <paramref name="entities"/> name (R2000 to R2013): part
        /// of the text, which AutoCAD 2021 has no object for once the drawing is open. Gives how many were taken out.
        /// </summary>
        private static int LeaveBorders(List<DxfEntity> entities)
        {
            HashSet<string> named = null;

            foreach (DxfEntity entity in entities)
            {
                if (entity is DxfMText words && words.BorderHandle() is string handle)
                {
                    (named = named ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(handle);
                }
            }

            return named == null
                ? 0
                : entities.RemoveAll(entity => entity is DxfPolyline && named.Contains(entity.Handle ?? string.Empty));
        }

        /// <summary>
        /// Places entities of the block, in its coordinates, where the INSERT puts them: each one a copy of itself moved, where
        /// its class holds the placing; an INSERT that cannot hold it exploded in its turn and its parts placed so; any other,
        /// all together, as the reader places it alone in a block of its own, one level deep. Given a walk, as for the INSERT
        /// exploded first, what the INSERTs to explode in their turn make is counted, and a block that inserts itself found,
        /// before any of them is exploded.
        /// </summary>
        private void PlaceParts(
            IReadOnlyList<DxfEntity> entities,
            GeoPoint3 origin,
            DxfFile file,
            int depth,
            List<DxfEntity> into,
            Walk walk = null,
            List<string> lost = null,
            bool intoSpace = false
        )
        {
            GeoTransform3 placing = PlacedFrom(origin);
            var slots = new List<object>();
            var pending = new List<DxfEntity>();
            var exploded = new List<DxfBlockReference>();

            foreach (DxfEntity entity in entities)
            {
                // An MTEXT of plain lines out of an INSERT not scaled alike comes out as a TEXT for each line, placed as texts
                // are, as AutoCAD 2021 explodes one. One with codes of its own, whose colours and heights Explode does not give
                // its lines, stays an MTEXT.
                if (
                    entity is DxfMText words
                    && !DxfOcsTransform.IsUniform3D(placing)
                    && depth < 64
                    && words.ColumnType == DxfColumnType.NoColumns
                    && words.Contents.Replace("\\P", "\n") == words.Text
                )
                {
                    slots.Add(words.Explode());
                    continue;
                }

                // An OLE2FRAME is copied where the placing keeps it upright, and left out, as AutoCAD cannot turn it, where not. Of
                // the types the library keeps as they are, an MLINE, a REGION and the bodies that have ACIS data are moved, as
                // AutoCAD keeps them.
                if (
                    !(entity is DxfUnknownEntity unknown)
                    || unknown.DxfName == "MLINE"
                    || unknown.DxfName == "REGION"
                    || DxfUnknownEntity.IsAcisBody(unknown.DxfName) && unknown.HasAcisData
                )
                {
                    try
                    {
                        DxfEntity moved = TransformExploded(entity, placing, intoSpace);

                        if (
                            depth == 0
                            && moved is DxfBlockReference
                            && entity is DxfBlockReference clipped
                            && clipped.Item.File.OpensWithExtensionDictionary(clipped.Item)
                            && KeepsClipsOfNested()
                        )
                        {
                            moved.Item.ClippedAs = clipped;
                        }

                        slots.Add(moved);
                        continue;
                    }
                    catch (Exception e)
                        when (e is ArgumentException
                            || e is NotSupportedException
                            || (e is InvalidOperationException && entity is DxfUnknownEntity)
                        )
                    {
                        // The class cannot hold its entity so placed.
                    }
                }

                // An MLINE that cannot be moved, its block scaled more one way than another, is placed as its lines and arcs.
                if (entity.Item.Type == "MLINE" && entity is DxfUnknownEntity mline && depth < 64)
                {
                    IReadOnlyList<DxfEntity> drawn;

                    try
                    {
                        drawn = mline.Explode();
                    }
                    catch (InvalidOperationException)
                    {
                        // No style of its handle or name to draw it by.
                        lost?.Add(entity.Item.Type);
                        continue;
                    }

                    slots.Add(drawn);
                    continue;
                }

                // A MULTILEADER that cannot hold the placing is left out, as it was before the reader read it, not drawn as the
                // lines the reader reads of it.
                if (entity is DxfMLeader)
                {
                    lost?.Add(entity.Item.Type);
                    continue;
                }

                if (entity is DxfBlockReference nested)
                {
                    // Its own parts, in this block's coordinates, placed in turn: the INSERT that cannot hold the placing is
                    // exploded one level more, as nothing else keeps its image; its slot the complement of its place.
                    if (depth < 64)
                    {
                        slots.Add(~exploded.Count);
                        exploded.Add(nested);
                    }

                    continue;
                }

                slots.Add(pending.Count);
                pending.Add(entity);
            }

            if (walk != null)
            {
                walk.Spend(slots.Count - exploded.Count);

                foreach (DxfBlockReference nested in exploded)
                {
                    CountExploded(nested, origin, file, walk, new List<DxfBlockReference>());
                }
            }

            List<DxfShape>[] shapes = pending.Count == 0 ? new List<DxfShape>[0] : PlacedAlone(pending, origin, file);

            foreach (object slot in slots)
            {
                if (slot is DxfEntity made)
                {
                    into.Add(made);
                    continue;
                }

                if (slot is IReadOnlyList<DxfEntity> parts)
                {
                    PlaceParts(parts, origin, file, depth + 1, into, lost: lost, intoSpace: intoSpace);
                    continue;
                }

                int at = (int)slot;

                if (at < 0)
                {
                    PlaceShearedNested(exploded[~at], placing, origin, file, depth + 1, into, lost, intoSpace);
                    continue;
                }

                int before = into.Count;

                foreach (DxfShape shape in shapes[at])
                {
                    DxfEntity part = Made(pending[at], shape);

                    if (part != null)
                    {
                        into.Add(part);
                    }
                }

                // What else makes nothing, as an empty TEXT, has nothing to lose.
                if (into.Count == before && CanBeLost(pending[at]))
                {
                    lost?.Add(pending[at].Item.Type);
                }
            }
        }

        /// <summary>
        /// Transforms a block entity into its exploded placement: resets group 51 (<see cref="DxfDimension.HorizontalRotation"/>)
        /// to 0 on non-ordinate dimensions exploded from a 3D-uniform insert, matching AutoCAD 2021, and unlinks any MTEXT
        /// columns.
        /// </summary>
        private static DxfEntity TransformExploded(DxfEntity entity, GeoTransform3 placing, bool intoSpace)
        {
            // An INSERT not scaled alike moves a HELIX to where its base point goes and leaves its shape, as AutoCAD 2021
            // explodes one.
            if (entity is DxfHelix helix && !DxfOcsTransform.IsUniform3D(placing))
            {
                GeoPoint3 at = helix.AxisBasePoint;
                placing = GeoTransform3.Translation(at.GetVectorTo(placing.Transform(at)));
            }

            DxfEntity copy = entity.TransformedCopy(
                placing,
                false,
                intoSpace ? true : (bool?)null,
                !DxfOcsTransform.IsUniform3D(placing) || placing.GetDeterminant() < 0.0
            );

            if (
                copy is DxfDimension dimension
                && !(dimension is DxfOrdinateDimension)
                && DxfOcsTransform.IsUniform3D(placing)
            )
            {
                dimension.ClearHorizontalRotation();
            }

            // A dimension of the block's constraints comes out hidden and drawn by no block, as AutoCAD 2021 explodes one.
            if (copy is DxfDimension constrained && DxfFile.IsOfConstraints(constrained))
            {
                constrained.DropPicture();
                constrained.Visible = false;
            }

            // A text held by its middle comes out of a mirrored INSERT with its first point about its second, where the fonts
            // measure it, not where the mirror takes the first: AutoCAD 2021's EXPLODE works it out again.
            if (
                copy is DxfDBText middle
                && middle.HorizontalMode == DxfTextHorizontalMode.TextMid
                && placing.GetDeterminant() < 0.0
            )
            {
                middle.Realign(true);
            }

            (copy as DxfMText)?.Unlink();

            // The attributes of an annotative block's INSERT, moved out of the one exploded.
            if (
                copy is DxfBlockReference insert
                && entity is DxfBlockReference source
                // Most INSERTs have none, and their blocks are not asked.
                && insert.AttributeCollection.Count > 0
                && source.TryBlockToExplode(source.Item.File)?.Annotative == DxfAnnotativeStates.True
            )
            {
                foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                {
                    attribute.HoldElevation();
                }
            }

            return copy;
        }

        /// <summary>
        /// Explodes a nested INSERT that could not hold <paramref name="outerPlacing"/> (sheared). A dimension in it is
        /// transformed once by the composed transform <c>outerPlacing * innerPlacing</c>, so its horizontal direction (51)
        /// reflects the whole placing and not an inner uniform mirror or turn alone. Every other entity, a nested INSERT
        /// included, is placed by the INSERT's own placing first and by this one's after, as before, so each placing
        /// is applied: a circle two levels down, in a block turned 30 degrees inside a block turned 30 degrees, stays
        /// with the line beside it. A MINSERT is placed in each of its cells, as the cells of an array stand, and not in
        /// the first alone: one 3 columns by 2 rows of a circle comes out as 6.
        /// </summary>
        private void PlaceShearedNested(
            DxfBlockReference nested,
            GeoTransform3 outerPlacing,
            GeoPoint3 outerOrigin,
            DxfFile file,
            int depth,
            List<DxfEntity> into,
            List<string> lost,
            bool intoSpace
        )
        {
            DxfBlockTableRecord innerBlock = nested.BlockToExplode(file);
            lost?.AddRange(innerBlock.Item.File.UnreadEntityNames(innerBlock.Handle) ?? new List<string>());
            DxfFile innerFile = file ?? innerBlock.File;
            GeoTransform3 placed = nested.PlacedFrom(innerBlock.Origin);

            // Each cell of a MINSERT is placed in its turn, as the cells of an array are, the first alone for an INSERT.
            foreach (GeoVector3 shift in nested.CellShifts(false))
            {
                bool moved = shift.X != 0.0 || shift.Y != 0.0 || shift.Z != 0.0;
                GeoTransform3 move = moved ? GeoTransform3.Translation(shift) : null;
                GeoTransform3 combined = outerPlacing.Multiply(moved ? move.Multiply(placed) : placed);
                var others = new List<DxfEntity>();

                void FlushOthers()
                {
                    if (others.Count == 0)
                    {
                        return;
                    }

                    var innerParts = new List<DxfEntity>();
                    nested.PlaceParts(
                        others,
                        innerBlock.Origin,
                        innerFile,
                        depth,
                        innerParts,
                        lost: lost,
                        intoSpace: intoSpace
                    );

                    if (moved)
                    {
                        for (int i = 0; i < innerParts.Count; i++)
                        {
                            innerParts[i] = innerParts[i].TransformedCopy(move, false);
                        }
                    }

                    PlaceParts(innerParts, outerOrigin, file, depth, into, lost: lost, intoSpace: intoSpace);
                    others.Clear();
                }

                List<DxfEntity> inners = innerBlock.ToList();
                LeaveBorders(inners);

                foreach (DxfEntity inner in inners)
                {
                    if (inner is DxfDimension)
                    {
                        try
                        {
                            DxfEntity copy = TransformExploded(inner, combined, intoSpace);
                            FlushOthers();
                            into.Add(copy);
                            continue;
                        }
                        catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                        {
                            // Fall through to the two-step path when the composed transform cannot be applied directly.
                        }
                    }

                    others.Add(inner);
                }

                FlushOthers();
            }
        }

        /// <summary>The block the INSERT explodes: its block found in a file where the INSERT is a copy in none; null where none exists.</summary>
        internal DxfBlockTableRecord TryBlockToExplode(DxfFile file)
        {
            DxfFile drawing = file != null && file.IsDetached ? file.Origin : file;
            return BlockTableRecord ?? (drawing == null || drawing.IsDetached ? null : Resolve(drawing, Name));
        }

        /// <summary>The block the INSERT explodes: its block found in a file where the INSERT is a copy in none.</summary>
        private DxfBlockTableRecord BlockToExplode(DxfFile file)
        {
            DxfBlockTableRecord block = TryBlockToExplode(file);

            if (block == null)
            {
                throw new InvalidOperationException("The drawing has no block " + Name + " for the INSERT to explode.");
            }

            return block;
        }

        /// <summary>
        /// Counts what <see cref="Parts"/> gives of the INSERT's block without making it: the INSERTs among the parts, each moved,
        /// are given back to be placed again; every other part is counted alone.
        /// </summary>
        private List<DxfBlockReference> Counted(DxfBlockTableRecord block, DxfFile file, Walk walk)
        {
            var inserts = new List<DxfBlockReference>();
            CountPlaced(block.ToList(), block.Origin, file, walk, inserts);
            return inserts;
        }

        /// <summary>
        /// Counts entities of a block placed as <see cref="PlaceParts"/> places them: one for each that is not an INSERT, one for
        /// each INSERT moved, kept in the list to be placed again, and one for each INSERT exploded in its turn, whose parts are
        /// counted so; an INSERT exploded of a block already on the walk's path refused.
        /// </summary>
        private void CountPlaced(
            IReadOnlyList<DxfEntity> entities,
            GeoPoint3 origin,
            DxfFile file,
            Walk walk,
            List<DxfBlockReference> inserts
        )
        {
            GeoTransform3 placing = PlacedFrom(origin);

            foreach (DxfEntity entity in entities)
            {
                if (!(entity is DxfBlockReference nested))
                {
                    walk.Spend(1);
                    continue;
                }

                try
                {
                    inserts.Add((DxfBlockReference)nested.GetTransformedCopy(placing));
                    walk.Spend(1);
                    continue;
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    // The INSERT cannot hold the placing.
                }

                // As deep as PlaceParts explodes: the path holds the block of the INSERT exploded first.
                if (walk.Path.Count <= 64)
                {
                    CountExploded(nested, origin, file, walk, inserts);
                }
            }
        }

        /// <summary>
        /// Counts an INSERT of the block exploded in its turn, as <see cref="PlaceParts"/> explodes it: one for it, and its parts
        /// placed so; refused when its block is already on the walk's path, being exploded further out.
        /// </summary>
        private void CountExploded(
            DxfBlockReference nested,
            GeoPoint3 origin,
            DxfFile file,
            Walk walk,
            List<DxfBlockReference> inserts
        )
        {
            DxfBlockTableRecord block = nested.BlockToExplode(file);

            if (!walk.Path.Add(block.Name))
            {
                throw new ArgumentException(
                    "The INSERT of " + block.Name + " would make the block " + block.Name + " insert itself."
                );
            }

            // Each cell of a MINSERT is placed in its turn, as PlaceShearedNested places them, and counted so.
            for (long cell = 0; cell < nested.SafeCellCount; cell++)
            {
                walk.Spend(1);
                CountPlaced(nested.Counted(block, file, walk), origin, file, walk, inserts);
            }

            walk.Path.Remove(block.Name);
        }

        /// <summary>
        /// The names of the blocks being exploded, from the INSERT's own inwards, and how many entities exploding may yet make,
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/> by default, as the reader places them.
        /// </summary>
        private sealed class Walk
        {
            private readonly string _name;
            private readonly int _most = new DxfReadOptions().MaxPlacedEntities;
            private long _left;

            internal Walk(string name, string block)
            {
                _name = name;
                _left = _most;
                Path.Add(block);
            }

            internal HashSet<string> Path { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal void Spend(int count)
            {
                _left -= count;

                if (_left < 0)
                {
                    throw new InvalidOperationException(
                        "Exploding the INSERT of "
                            + _name
                            + " would make more than "
                            + _most.ToString(CultureInfo.InvariantCulture)
                            + " entities, the bound of DxfReadOptions.MaxPlacedEntities."
                    );
                }
            }
        }

        /// <summary>
        /// The shapes the reader places of entities alone, each by its own, as this INSERT places them: written in a drawing of
        /// one block that holds them, each on a layer of its own to tell its shapes by, and one INSERT of it with this one's
        /// point, scales, angle and normal; no nested INSERT among them, so nothing past them is placed.
        /// </summary>
        private List<DxfShape>[] PlacedAlone(IReadOnlyList<DxfEntity> entities, GeoPoint3 origin, DxfFile file)
        {
            var text = new StringBuilder();

            void Group(int code, string value) =>
                text.Append(code.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(value).Append('\n');

            Group(0, "SECTION");
            Group(2, "HEADER");

            if (file?.Version != null)
            {
                Group(9, "$ACADVER");
                Group(1, file.Version);
            }

            Group(0, "ENDSEC");
            Group(0, "SECTION");
            Group(2, "BLOCKS");
            Group(0, "BLOCK");
            Group(8, "0");
            Group(2, "EXPLODED");
            Group(70, "0");
            Group(10, Numbers.Exact(origin.X + 0.0));
            Group(20, Numbers.Exact(origin.Y + 0.0));
            Group(30, Numbers.Exact(origin.Z + 0.0));
            Group(3, "EXPLODED");

            for (int i = 0; i < entities.Count; i++)
            {
                bool head = true;
                Group(0, entities[i].Item.Type);
                Group(8, "E" + i.ToString(CultureInfo.InvariantCulture));

                foreach (DxfTypedValue group in entities[i].Item.Groups)
                {
                    head &= group.TypeCode != 0;

                    if (!(head && group.TypeCode == 8))
                    {
                        Group(group.TypeCode, group.Value);
                    }
                }
            }

            Group(0, "ENDBLK");
            Group(8, "0");
            Group(0, "ENDSEC");
            Group(0, "SECTION");
            Group(2, "ENTITIES");
            Group(0, "INSERT");
            Group(8, "0");
            Group(2, "EXPLODED");

            if (Shown(out _) != null)
            {
                GeoVector3 normal = Normal;
                GeoPoint3 pos = WorldToOcs(normal, Position);
                GeoVector3 scale = ScaleFactors;
                double degrees = Rotation * (180.0 / Math.PI);
                Group(10, Numbers.Exact(pos.X + 0.0));
                Group(20, Numbers.Exact(pos.Y + 0.0));
                Group(30, Numbers.Exact(pos.Z + 0.0));
                Group(41, Numbers.Exact(scale.X + 0.0));
                Group(42, Numbers.Exact(scale.Y + 0.0));
                Group(43, Numbers.Exact(scale.Z + 0.0));
                Group(50, Numbers.Exact(degrees + 0.0));
                Group(210, Numbers.Exact(normal.X + 0.0));
                Group(220, Numbers.Exact(normal.Y + 0.0));
                Group(230, Numbers.Exact(normal.Z + 0.0));
            }
            else
            {
                foreach (int code in new[] { 10, 20, 30, 41, 42, 43, 50, 210, 220, 230 })
                {
                    string value = GetString(code);

                    if (value != null)
                    {
                        Group(code, value);
                    }
                }
            }

            Group(0, "ENDSEC");
            Group(0, "EOF");

            var shapes = new List<DxfShape>[entities.Count];

            for (int i = 0; i < shapes.Length; i++)
            {
                shapes[i] = new List<DxfShape>();
            }

            foreach (
                DxfShape shape in DxfReader
                    .Parse(text.ToString(), new DxfReadOptions { Tolerance = Tolerance.Default })
                    .Shapes
            )
            {
                if (
                    shape.BlockPath.Count == 1
                    && shape.Layer.Length > 1
                    && shape.Layer[0] == 'E'
                    && int.TryParse(
                        shape.Layer.Substring(1),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int at
                    )
                    && at < shapes.Length
                )
                {
                    shapes[at].Add(shape);
                }
            }

            return shapes;
        }

        /// <summary>The placing of the block whose origin is given: its axes as <see cref="Placing"/>, its origin taken to the insertion point.</summary>
        internal GeoTransform3 PlacedFrom(GeoPoint3 origin)
        {
            GeoVector3 scale = ScaleFactors;
            return BuildPlacement(Position, Normal, Rotation, scale.X, scale.Y, scale.Z, origin);
        }

        private static GeoTransform3 BuildPlacement(
            GeoPoint3 position,
            GeoVector3 normal,
            double rotation,
            double scaleX,
            double scaleY,
            double scaleZ,
            GeoPoint3 origin
        )
        {
            OcsAxes(normal, out GeoVector3 u, out GeoVector3 v);
            double cos = Math.Cos(rotation);
            double sin = Math.Sin(rotation);
            GeoVector3 x = u.Multiply(cos).Add(v.Multiply(sin)).Multiply(scaleX);
            GeoVector3 y = v.Multiply(cos).Subtract(u.Multiply(sin)).Multiply(scaleY);
            GeoVector3 z = normal.Multiply(scaleZ);
            double sx = x.X * origin.X + y.X * origin.Y + z.X * origin.Z;
            double sy = x.Y * origin.X + y.Y * origin.Y + z.Y * origin.Z;
            double sz = x.Z * origin.X + y.Z * origin.Y + z.Z * origin.Z;
            return new GeoTransform3(
                new double[,]
                {
                    { x.X, y.X, z.X, position.X - sx },
                    { x.Y, y.Y, z.Y, position.Y - sy },
                    { x.Z, y.Z, z.Z, position.Z - sz },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
        }

        /// <summary>A new entity of a placed shape with the look of the entity of the block it came of.</summary>
        private static DxfEntity Made(DxfEntity entity, DxfShape shape)
        {
            DxfEntity made;

            try
            {
                made = Of(DxfFile.Detached(shape.Shape));
            }
            catch (ArgumentException)
            {
                // A shape the writer does not write as one entity of its own is left out.
                return null;
            }

            made.Layer = entity.Layer;
            made.ColorIndex = entity.ColorIndex;
            made.TrueColor = entity.TrueColor;
            made.Linetype = entity.Linetype;
            made.LinetypeScale = entity.LinetypeScale;
            made.LineWeight = entity.LineWeight;
            made.Visible = entity.Visible;

            if (shape.Thickness != 0.0 && Thick.Contains(made.Item.Type))
            {
                made.Item.Thickness = shape.Thickness;
            }

            return made;
        }
    }
}
