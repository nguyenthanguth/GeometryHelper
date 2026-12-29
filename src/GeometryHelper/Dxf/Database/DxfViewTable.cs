using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The VIEW table of a DXF file, as AutoCAD's <c>ViewTable</c>: the named views, each a <see cref="DxfViewTableRecord"/>,
    /// in the order of the file, found by name, added to and erased from.
    /// </summary>
    /// <remarks>
    /// <c>db.ViewTable.Add(new DxfViewTableRecord { Name = "Stair core", CenterPoint = new GeoPoint2(18450, 6200), Height = 9000,
    /// Width = 14400 })</c> adds a view of model space 14 400 wide and 9 000 high about (18 450, 6 200), written as AutoCAD
    /// 2021 writes one its -VIEW Window saved: looking down Z at the origin with a lens of 50, no clipping and no twist.
    /// </remarks>
    public sealed class DxfViewTable : DxfSymbolTable, IEnumerable<DxfViewTableRecord>
    {
        private readonly DxfFile _file;

        internal DxfViewTable(DxfFile file, DxfItem item)
            : base(item)
        {
            _file = file;
        }

        /// <summary>Gets the view of a name, letters of either case the same.</summary>
        /// <param name="key">The name.</param>
        /// <returns>The view.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the table has no view of the name.</exception>
        public new DxfViewTableRecord this[string key] => (DxfViewTableRecord)base[key];

        /// <summary>Gets an enumerator over the views, in the order of the file, those added after them.</summary>
        /// <returns>The enumerator.</returns>
        public new IEnumerator<DxfViewTableRecord> GetEnumerator()
        {
            foreach (DxfItem item in _file.TableItems("VIEW").ToArray())
            {
                if (!item.IsRemoved)
                {
                    yield return DxfViewTableRecord.Of(item);
                }
            }
        }

        IEnumerator<DxfViewTableRecord> IEnumerable<DxfViewTableRecord>.GetEnumerator() => GetEnumerator();

        private protected override IEnumerable<DxfSymbolTableRecord> Records()
        {
            foreach (DxfViewTableRecord record in this)
            {
                yield return record;
            }
        }

        private protected override void AddRecord(DxfSymbolTableRecord record)
        {
            if (!(record is DxfViewTableRecord view))
            {
                throw new ArgumentException(
                    "The VIEW table takes a DxfViewTableRecord, and was given a " + record.GetType().Name + ".",
                    "value"
                );
            }

            view.AddTo(_file);
        }
    }

    /// <summary>
    /// A named view of a DXF file, as AutoCAD's <c>ViewTableRecord</c>, read from its VIEW record: its name, the point at its
    /// centre and its height and width in the units of its space, whether it is of paper space, and the layer state its layer
    /// snapshot is kept in.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021's -VIEW Window of the corners (10, 20) and (110, 80) saves the view of the centre (60, 50), 100 wide and
    /// 60 high. A view of a file is changed by its setters, its record written anew, every other group kept; a setter given
    /// the value its getter gives changes nothing. A view made in code is of model space, about the origin, until it is given
    /// others, and is written when it is added to a <see cref="DxfViewTable"/>.
    /// </remarks>
    public sealed class DxfViewTableRecord : DxfSymbolTableRecord
    {
        // The groups of AcDbViewTableRecord in the order AutoCAD writes them, after AcDbSymbolTableRecord.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[]
            {
                100,
                100,
                2,
                70,
                40,
                10,
                20,
                41,
                11,
                21,
                31,
                12,
                22,
                32,
                42,
                43,
                44,
                50,
                71,
                281,
                72,
                110,
                120,
                130,
                111,
                121,
                131,
                112,
                122,
                132,
                345,
                346,
                79,
                146,
                73,
                332,
                334,
                348,
                361,
            }
        );

        // The extension dictionary's entry AutoCAD 2021 keeps a view's layer snapshot in, its state named by group 302.
        private const string ViewInfo = "ADSK_XREC_VTRVIEWINFO";

        private GeoPoint2 _center = GeoPoint2.Origin;
        private double _height = 1.0;
        private double _width = 1.0;
        private GeoPoint3 _target = GeoPoint3.Origin;
        private double _twist;
        private bool _paper;
        private bool _ucsAssociated;
        private GeoPoint3 _ucsOrigin = GeoPoint3.Origin;
        private GeoVector3 _ucsXAxis = GeoVector3.XAxis;
        private GeoVector3 _ucsYAxis = GeoVector3.YAxis;
        private DxfOrthographicView _ucsOrthographic = DxfOrthographicView.NonOrthoView;
        private double _elevation;
        private string _ucsHandle;
        private string _ucsName;

        // The direction, lens, clips and view mode of a view made in code, by their codes, over AutoCAD's own.
        private readonly Dictionary<int, string> _made = new Dictionary<int, string>();

        /// <summary>Initializes a view made in code, of model space about the origin, to be added to a <see cref="DxfViewTable"/> with its <see cref="DxfSymbolTableRecord.Name"/> given.</summary>
        public DxfViewTableRecord() { }

        private DxfViewTableRecord(DxfItem item)
            : base(item) { }

        /// <summary>Gets or sets the point at the centre of the view (groups 10, 20), as AutoCAD's <c>CenterPoint</c>, in the display coordinates of its space.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public GeoPoint2 CenterPoint
        {
            get => Item == null ? _center : new GeoPoint2(Real(10, 0.0), Real(20, 0.0));
            set
            {
                if (!(Guard.IsFinite(value.X) && Guard.IsFinite(value.Y)))
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                if (Item == null)
                {
                    _center = value;
                }
                else if (!(Same(value.X, CenterPoint.X) && Same(value.Y, CenterPoint.Y)))
                {
                    SetValues(
                        new KeyValuePair<int, string>(10, Numbers.Exact(value.X + 0.0)),
                        new KeyValuePair<int, string>(20, Numbers.Exact(value.Y + 0.0))
                    );
                }
            }
        }

        /// <summary>Gets or sets the height of the view (group 40), as AutoCAD's <c>Height</c>, in the units of its space.</summary>
        /// <exception cref="ArgumentException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double Height
        {
            get => Item == null ? _height : Real(40, 1.0);
            set => SetSize(40, value, Height, ref _height);
        }

        /// <summary>Gets or sets the width of the view (group 41), as AutoCAD's <c>Width</c>, in the units of its space.</summary>
        /// <exception cref="ArgumentException">Thrown when the width set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double Width
        {
            get => Item == null ? _width : Real(41, 1.0);
            set => SetSize(41, value, Width, ref _width);
        }

        /// <summary>
        /// Gets or sets whether the view is of paper space (flag 1 of group 70), as AutoCAD's <c>IsPaperspaceView</c>: a layout
        /// view, which -VIEW ? lists with a P.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public bool IsPaperspaceView
        {
            get => Item == null ? _paper : (Flags & 1) != 0;
            set
            {
                if (Item == null)
                {
                    _paper = value;
                }
                else if (value != IsPaperspaceView)
                {
                    int flags = value ? Flags | 1 : Flags & ~1;
                    SetValues(new KeyValuePair<int, string>(70, flags.ToString(CultureInfo.InvariantCulture)));
                }
            }
        }

        /// <summary>Gets or sets the target of the view (groups 12, 22, 32), as AutoCAD's <c>Target</c>, in world coordinates; the origin where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public GeoPoint3 Target
        {
            get => Item == null ? _target : new GeoPoint3(Real(12, 0.0), Real(22, 0.0), Real(32, 0.0));
            set
            {
                if (!value.IsValid)
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                if (Item == null)
                {
                    _target = value;
                }
                else if (!(Same(value.X, Target.X) && Same(value.Y, Target.Y) && Same(value.Z, Target.Z)))
                {
                    SetTriple(12, value.X, value.Y, value.Z);
                }
            }
        }

        /// <summary>Gets or sets the direction the view looks from towards its target (groups 11, 21, 31), as AutoCAD's <c>ViewDirection</c>; Z where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public GeoVector3 ViewDirection
        {
            get => new GeoVector3(Real(11, 0.0), Real(21, 0.0), Real(31, 1.0));
            set
            {
                CheckDirection(value);

                if (
                    !(
                        Same(value.X, ViewDirection.X)
                        && Same(value.Y, ViewDirection.Y)
                        && Same(value.Z, ViewDirection.Z)
                    )
                )
                {
                    SetTriple(11, value.X, value.Y, value.Z);
                }
            }
        }

        /// <summary>Gets or sets the length of the lens of a perspective view (group 42), as AutoCAD's <c>LensLength</c>, in millimetres; 50 where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when the length set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double LensLength
        {
            get => Real(42, 50.0);
            set
            {
                if (!(Guard.IsFinite(value) && value > 0.0))
                {
                    throw new ArgumentException(
                        "A lens has a length, a finite number above nought: "
                            + value.ToString("R", CultureInfo.InvariantCulture)
                            + " is not.",
                        nameof(value)
                    );
                }

                SetReal(42, value, LensLength);
            }
        }

        /// <summary>
        /// Gets or sets how far the front clipping plane stands from the target towards the eye (group 43), as AutoCAD's
        /// <c>FrontClipDistance</c>; nought where the record gives none. It clips where <see cref="FrontClipEnabled"/> is on.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the distance set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double FrontClipDistance
        {
            get => Real(43, 0.0);
            set
            {
                Guard.Argument(Guard.IsFinite(value), nameof(value), "A clipping plane's distance is a finite number.");
                SetReal(43, value, FrontClipDistance);
            }
        }

        /// <summary>Gets or sets how far the back clipping plane stands from the target (group 44), as AutoCAD's <c>BackClipDistance</c>; nought where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when the distance set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double BackClipDistance
        {
            get => Real(44, 0.0);
            set
            {
                Guard.Argument(Guard.IsFinite(value), nameof(value), "A clipping plane's distance is a finite number.");
                SetReal(44, value, BackClipDistance);
            }
        }

        /// <summary>Gets or sets whether the view is a perspective one (bit 1 of group 71), as AutoCAD's <c>PerspectiveEnabled</c> and VIEWMODE 1.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public bool PerspectiveEnabled
        {
            get => (Whole(71, 0) & 1) != 0;
            set => SetMode(1, value);
        }

        /// <summary>Gets or sets whether the view is clipped at the front (bit 2 of group 71), as AutoCAD's <c>FrontClipEnabled</c> and VIEWMODE 2.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public bool FrontClipEnabled
        {
            get => (Whole(71, 0) & 2) != 0;
            set => SetMode(2, value);
        }

        /// <summary>Gets or sets whether the view is clipped at the back (bit 4 of group 71), as AutoCAD's <c>BackClipEnabled</c> and VIEWMODE 4.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public bool BackClipEnabled
        {
            get => (Whole(71, 0) & 4) != 0;
            set => SetMode(4, value);
        }

        /// <summary>
        /// Gets or sets whether the front clipping plane is at the eye, its distance not read (bit 16 of group 71 off), as
        /// AutoCAD's <c>FrontClipAtEye</c> and VIEWMODE 16; true where the record gives none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public bool FrontClipAtEye
        {
            get => (Whole(71, 0) & 16) == 0;
            set => SetMode(16, !value);
        }

        private void SetMode(int bit, bool on)
        {
            int now = Whole(71, 0);
            int then = on ? now | bit : now & ~bit;

            if (then != now)
            {
                SetValues(new KeyValuePair<int, string>(71, then.ToString(CultureInfo.InvariantCulture)));
            }
        }

        private void SetReal(int code, double value, double now)
        {
            if (!Same(value, now))
            {
                SetValues(new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0)));
            }
        }

        private static void CheckDirection(GeoVector3 value)
        {
            if (!(Guard.IsFinite(value.X) && Guard.IsFinite(value.Y) && Guard.IsFinite(value.Z)) || value.Length <= 0.0)
            {
                throw new ArgumentException(
                    "A view looks along a direction of finite numbers and some length: " + value + " is not one.",
                    nameof(value)
                );
            }
        }

        /// <summary>
        /// Gets or sets the twist of the view about its direction (group 50), as AutoCAD's <c>ViewTwist</c>, in radians.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased.</exception>
        public double ViewTwist
        {
            get => Item == null ? _twist : Real(50, 0.0) * Math.PI / 180.0;
            set
            {
                if (!Guard.IsFinite(value))
                {
                    throw new ArgumentException("A view's twist is a finite number of radians.", nameof(value));
                }

                if (Item == null)
                {
                    _twist = value;
                }
                else if (!Same(value, ViewTwist))
                {
                    SetValues(new KeyValuePair<int, string>(50, Numbers.Exact(value * 180.0 / Math.PI + 0.0)));
                }
            }
        }

        /// <summary>
        /// Gets or sets whether a user coordinate system is associated with the view (group 72), as AutoCAD's
        /// <c>IsUcsAssociatedToView</c>: true when the view stores a UCS origin, axes, orthographic type, elevation and optional
        /// named UCS handle (R2000 and later); false otherwise.
        /// </summary>
        /// <value>
        /// Set true, writes group 72 of 1 with the UCS groups (110, 111, 112, optional 345, 79, 146); set false, writes 72 of 0
        /// and removes any stored UCS groups. Setting the value the view already has changes nothing.
        /// </value>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public bool IsUcsAssociated
        {
            get => Item == null ? _ucsAssociated : Whole(72, 0) != 0;
            set
            {
                if (Item == null)
                {
                    _ucsAssociated = value;
                    return;
                }

                CheckNotErased();

                if (value == IsUcsAssociated)
                {
                    return;
                }

                Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");

                if (value)
                {
                    WriteFullUcs(UcsOrigin, UcsXAxis, UcsYAxis, UcsOrthographicType, Elevation, UcsHandle);
                }
                else
                {
                    SetValues(
                        new KeyValuePair<int, string>(72, "0"),
                        new KeyValuePair<int, string>(110, null),
                        new KeyValuePair<int, string>(120, null),
                        new KeyValuePair<int, string>(130, null),
                        new KeyValuePair<int, string>(111, null),
                        new KeyValuePair<int, string>(121, null),
                        new KeyValuePair<int, string>(131, null),
                        new KeyValuePair<int, string>(112, null),
                        new KeyValuePair<int, string>(122, null),
                        new KeyValuePair<int, string>(132, null),
                        new KeyValuePair<int, string>(345, null),
                        new KeyValuePair<int, string>(346, null),
                        new KeyValuePair<int, string>(79, null),
                        new KeyValuePair<int, string>(146, null)
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets the origin of the view's associated user coordinate system (groups 110, 120, 130) in world coordinates;
        /// the world origin where the record gives none.
        /// </summary>
        /// <value>Set, associates a UCS with the view when none is associated yet and writes groups 110, 120 and 130.</value>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public GeoPoint3 UcsOrigin
        {
            get => Item == null ? _ucsOrigin : Triple(110, 0.0, 0.0, 0.0, (x, y, z) => new GeoPoint3(x, y, z));
            set
            {
                if (!value.IsValid)
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                if (Item == null)
                {
                    _ucsOrigin = value;
                    _ucsAssociated = true;
                    return;
                }

                CheckNotErased();
                GeoPoint3 now = UcsOrigin;

                if (!IsUcsAssociated)
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    WriteFullUcs(value, UcsXAxis, UcsYAxis, UcsOrthographicType, Elevation, UcsHandle);
                }
                else if (!(Same(value.X, now.X) && Same(value.Y, now.Y) && Same(value.Z, now.Z)))
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    SetTriple(110, value.X, value.Y, value.Z);
                }
            }
        }

        /// <summary>
        /// Gets or sets the X axis of the view's associated user coordinate system (groups 111, 121, 131) in world coordinates;
        /// the world X axis where the record gives none.
        /// </summary>
        /// <value>Set, associates a UCS with the view when none is associated yet and writes groups 111, 121 and 131.</value>
        /// <exception cref="ArgumentException">Thrown when the direction set is not of finite numbers or has no length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public GeoVector3 UcsXAxis
        {
            get => Item == null ? _ucsXAxis : Triple(111, 1.0, 0.0, 0.0, (x, y, z) => new GeoVector3(x, y, z));
            set => SetUcsAxis(111, value, UcsXAxis, ref _ucsXAxis, isX: true);
        }

        /// <summary>
        /// Gets or sets the Y axis of the view's associated user coordinate system (groups 112, 122, 132) in world coordinates;
        /// the world Y axis where the record gives none.
        /// </summary>
        /// <value>Set, associates a UCS with the view when none is associated yet and writes groups 112, 122 and 132.</value>
        /// <exception cref="ArgumentException">Thrown when the direction set is not of finite numbers or has no length.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public GeoVector3 UcsYAxis
        {
            get => Item == null ? _ucsYAxis : Triple(112, 0.0, 1.0, 0.0, (x, y, z) => new GeoVector3(x, y, z));
            set => SetUcsAxis(112, value, UcsYAxis, ref _ucsYAxis, isX: false);
        }

        /// <summary>
        /// Gets or sets the orthographic type of the view's associated user coordinate system (group 79), as AutoCAD's
        /// <c>UcsOrthographic</c>; <see cref="DxfOrthographicView.NonOrthoView"/> where the record gives none.
        /// </summary>
        /// <value>Set, associates a UCS with the view when none is associated yet and writes group 79.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not a defined <see cref="DxfOrthographicView"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public DxfOrthographicView UcsOrthographicType
        {
            get
            {
                if (Item == null)
                {
                    return _ucsOrthographic;
                }

                int view = Whole(79, 0);
                return view >= 0 && view <= 6 ? (DxfOrthographicView)view : DxfOrthographicView.NonOrthoView;
            }
            set
            {
                if ((int)value < 0 || (int)value > 6)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "An orthographic type is one of DxfOrthographicView (0 to 6)."
                    );
                }

                if (Item == null)
                {
                    _ucsOrthographic = value;
                    _ucsAssociated = true;
                    return;
                }

                CheckNotErased();

                if (!IsUcsAssociated)
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    WriteFullUcs(UcsOrigin, UcsXAxis, UcsYAxis, value, Elevation, UcsHandle);
                }
                else if (value != UcsOrthographicType)
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    SetValues(new KeyValuePair<int, string>(79, ((int)value).ToString(CultureInfo.InvariantCulture)));
                }
            }
        }

        /// <summary>
        /// Gets or sets the elevation of the view's associated user coordinate system (group 146), as AutoCAD's
        /// <c>Elevation</c>; nought where the record gives none.
        /// </summary>
        /// <value>Set, associates a UCS with the view when none is associated yet and writes group 146.</value>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the elevation set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public double Elevation
        {
            get => Item == null ? _elevation : Real(146, 0.0);
            set
            {
                Guard.Finite(value, nameof(value), "An elevation has to be a finite number.");

                if (Item == null)
                {
                    _elevation = value;
                    _ucsAssociated = true;
                    return;
                }

                CheckNotErased();

                if (!IsUcsAssociated)
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    WriteFullUcs(UcsOrigin, UcsXAxis, UcsYAxis, UcsOrthographicType, value, UcsHandle);
                }
                else if (!Same(value, Elevation))
                {
                    Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                    SetValues(new KeyValuePair<int, string>(146, Numbers.Exact(value + 0.0)));
                }
            }
        }

        /// <summary>
        /// Gets or sets the hexadecimal handle of the named UCS table record associated with the view (group 345); null when
        /// the view has no named UCS.
        /// </summary>
        /// <value>
        /// Set to a hexadecimal handle, associates a UCS with the view when none is associated yet and writes group 345; set to
        /// null, empty or <c>"0"</c>, removes group 345.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when a non-empty value is not a valid non-zero hexadecimal handle.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public string UcsHandle
        {
            get
            {
                if (Item == null)
                {
                    return _ucsHandle;
                }

                string handle = Item.File.ValueOf(Item, 345)?.Trim();
                return string.IsNullOrEmpty(handle) || handle == "0" ? null : handle;
            }
            set
            {
                string normalized = NormalizeHandle(value, nameof(value));

                if (Item == null)
                {
                    _ucsHandle = normalized;
                    _ucsName = null;

                    if (normalized != null)
                    {
                        _ucsAssociated = true;
                    }

                    return;
                }

                CheckNotErased();

                if (DxfDatabase.SameHandle(normalized, UcsHandle))
                {
                    return;
                }

                Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");

                if (normalized == null)
                {
                    SetValues(new KeyValuePair<int, string>(345, null));
                }
                else if (!IsUcsAssociated)
                {
                    WriteFullUcs(UcsOrigin, UcsXAxis, UcsYAxis, UcsOrthographicType, Elevation, normalized);
                }
                else
                {
                    SetValues(new KeyValuePair<int, string>(345, normalized));
                }
            }
        }

        /// <summary>
        /// Gets or sets the name of the named user coordinate system associated with the view (the UCS table record referenced
        /// by group 345), as AutoCAD's <c>UcsName</c> gives its id; null when the view names none.
        /// </summary>
        /// <value>
        /// Set to the name of a record in the drawing's <see cref="DxfDatabase.UcsTable"/>, writes its handle in group 345 (and
        /// associates a UCS when none is associated yet); set to null or empty, clears group 345. On a view made in code, the
        /// name is resolved against the file's UCS table when added to <see cref="DxfViewTable"/>.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the UCS table has no record of the given name.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the view is erased, or set on a file older than R2000 (AC1015).</exception>
        public string UcsName
        {
            get
            {
                if (Item == null)
                {
                    return _ucsName;
                }

                string handle = UcsHandle;

                if (handle == null)
                {
                    return null;
                }

                foreach (DxfItem record in Item.File.TableItems("UCS"))
                {
                    if (!record.IsRemoved && DxfDatabase.SameHandle(record.Handle, handle))
                    {
                        return DxfReader.NameOf(Item.File.ValueOf(record, 2) ?? string.Empty);
                    }
                }

                return null;
            }
            set
            {
                string normalized = string.IsNullOrEmpty(value) ? null : value;

                if (Item == null)
                {
                    _ucsName = normalized;
                    _ucsHandle = null;

                    if (normalized != null)
                    {
                        _ucsAssociated = true;
                    }

                    return;
                }

                CheckNotErased();

                if (normalized == null)
                {
                    UcsHandle = null;
                    return;
                }

                string handle = FindUcsHandle(Item.File, normalized, nameof(value));
                UcsHandle = handle;
            }
        }

        /// <summary>
        /// Gets or sets the layer state the view's layer snapshot is kept in, as AutoCAD's <c>LayerState</c>: the group 302 of
        /// the XRECORD ADSK_XREC_VTRVIEWINFO of its extension dictionary, ACAD_VIEWS_ and the view's name as AutoCAD 2021 names
        /// the hidden state it saves; empty where the view keeps none.
        /// </summary>
        /// <value>
        /// Set, written as AutoCAD 2021 writes it: the XRECORD's 290 of nought, the 302 and its 293 and 294 of nought, the
        /// extension dictionary made where the view has none; empty takes the 302 out. The state itself is the drawing's, kept
        /// by <see cref="DxfDatabase.LayerStateManager"/>.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a view in no file, or one erased.</exception>
        public string LayerState
        {
            get
            {
                DxfXrecord info = Info();
                return info?.Data.Where(g => g.TypeCode == 302).Select(g => g.Value).FirstOrDefault() ?? string.Empty;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (Item == null || IsErased)
                {
                    throw new InvalidOperationException(
                        "The view " + Name + " is in no file, and is given no layer snapshot."
                    );
                }

                if (string.Equals(value, LayerState, StringComparison.Ordinal))
                {
                    return;
                }

                var data = new List<DxfTypedValue> { new DxfTypedValue(290, "0") };

                if (value.Length > 0)
                {
                    data.Add(new DxfTypedValue(302, value));
                    data.Add(new DxfTypedValue(293, "0"));
                }

                DxfXrecord info = Info();

                // The layout the view was saved in, groups 292 and 330, stays where the record had it.
                if (info != null)
                {
                    data.AddRange(info.Data.Where(g => g.TypeCode == 292 || g.TypeCode == 330));
                }

                data.Add(new DxfTypedValue(294, "0"));

                if (info != null)
                {
                    info.Data = data;
                    return;
                }

                CreateExtensionDictionary();
                ExtensionDictionary.SetAt(ViewInfo, new DxfXrecord { Data = data });
            }
        }

        /// <summary>
        /// Gets or sets the layout a view of paper space was saved in, as AutoCAD's <c>Layout</c>: the handle in group 330 of the
        /// XRECORD ADSK_XREC_VTRVIEWINFO of its extension dictionary. Null where the view names none, as a view of model space
        /// does not, or the layout is gone.
        /// </summary>
        /// <value>
        /// Set, written as AutoCAD 2021 writes a view saved in Layout1: the XRECORD's 290 and 292 of nought, the 330 and its 294
        /// of nought, the extension dictionary made where the view has none; a record that has a layer snapshot keeps it and takes
        /// the 330 in before its 294. Null takes the 330 out.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the layout set is not one of the drawing's.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set on a view in no file, or one erased.</exception>
        public DxfLayout Layout
        {
            get
            {
                string handle = Info()?.Data.Where(g => g.TypeCode == 330).Select(g => g.Value).FirstOrDefault();

                return string.IsNullOrWhiteSpace(handle)
                    ? null
                    : Item.File.Database?.Layouts.FirstOrDefault(l => DxfDatabase.SameHandle(l.Handle, handle.Trim()));
            }
            set
            {
                if (Item == null || IsErased)
                {
                    throw new InvalidOperationException("The view " + Name + " is in no file, and is given no layout.");
                }

                if (
                    value != null
                    && (
                        value.Item == null
                        || value.IsErased
                        || value.Item.File != Item.File
                        || !Item.File.Database.Layouts.Any(l => ReferenceEquals(l, value))
                    )
                )
                {
                    throw new ArgumentException("The layout is not one of the drawing's.", nameof(value));
                }

                if (DxfDatabase.SameHandle(value?.Handle, Layout?.Handle))
                {
                    return;
                }

                DxfXrecord info = Info();
                var data = new List<DxfTypedValue>();

                if (info == null && value == null)
                {
                    return;
                }

                if (info != null)
                {
                    data.AddRange(info.Data.Where(g => g.TypeCode != 330));
                }
                else
                {
                    data.Add(new DxfTypedValue(290, "0"));
                    data.Add(new DxfTypedValue(292, "0"));
                    data.Add(new DxfTypedValue(294, "0"));
                }

                if (value != null)
                {
                    int before = data.FindIndex(g => g.TypeCode == 294);
                    data.Insert(before < 0 ? data.Count : before, new DxfTypedValue(330, value.Handle));
                }

                if (info != null)
                {
                    info.Data = data;
                    return;
                }

                CreateExtensionDictionary();
                ExtensionDictionary.SetAt(ViewInfo, new DxfXrecord { Data = data });
            }
        }

        /// <summary>
        /// Erases the view from its table, as AutoCAD's <c>Erase</c> of a named view: its extension dictionary erased with what it
        /// holds, its VIEW record taken out and the table's count lowered by one.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the view is in no file or is erased already.</exception>
        public override void Erase()
        {
            if (Item == null)
            {
                throw new InvalidOperationException("The view " + Name + " is in no file to be erased from.");
            }

            if (IsErased)
            {
                throw new InvalidOperationException("The view " + Name + " is erased already.");
            }

            DxfDBDictionary extension = ExtensionDictionary;

            if (extension != null)
            {
                foreach (string key in extension.Select(e => e.Key).ToList())
                {
                    extension.Remove(key);
                }

                ReleaseExtensionDictionary();
            }

            Item.File.RemoveTableRecord(Item, "VIEW");
        }

        /// <summary>The object of a VIEW record, made once.</summary>
        internal static DxfViewTableRecord Of(DxfItem item) =>
            item.Wrapper as DxfViewTableRecord ?? (DxfViewTableRecord)item.KeepWrapper(new DxfViewTableRecord(item));

        /// <summary>Writes the view made in code into a file's VIEW table, as AutoCAD 2021 writes one, and stands for its record from then on.</summary>
        internal void AddTo(DxfFile file)
        {
            bool since2000 = file.Supports(1015);
            bool since2007 = file.Supports(1021);
            string wireframe = since2007 ? VisualStyle(file) : null;
            string ucsHandle =
                since2000 && _ucsAssociated
                    ? (_ucsHandle ?? (_ucsName != null ? FindUcsHandle(file, _ucsName, nameof(UcsName)) : null))
                    : null;
            DxfItem item = file.AddTableRecord("VIEW", "AcDbViewTableRecord", b =>
            {
                b.Group(2, Name);
                b.Group(70, _paper ? "1" : "0");
                b.Group(40, Numbers.Exact(_height));
                b.Group(10, Numbers.Exact(_center.X + 0.0));
                b.Group(20, Numbers.Exact(_center.Y + 0.0));
                b.Group(41, Numbers.Exact(_width));
                b.Group(11, Made(11, "0.0"));
                b.Group(21, Made(21, "0.0"));
                b.Group(31, Made(31, "1.0"));
                b.Group(12, Written(_target.X));
                b.Group(22, Written(_target.Y));
                b.Group(32, Written(_target.Z));
                b.Group(42, Made(42, "50.0"));
                b.Group(43, Made(43, "0.0"));
                b.Group(44, Made(44, "0.0"));
                b.Group(50, Written(_twist * 180.0 / Math.PI));
                b.Group(71, Made(71, "0"));

                if (since2000)
                {
                    b.Group(281, "0");

                    if (_ucsAssociated)
                    {
                        b.Group(72, "1");
                        WriteTriple(b, 110, _ucsOrigin.X, _ucsOrigin.Y, _ucsOrigin.Z);
                        WriteTriple(b, 111, _ucsXAxis.X, _ucsXAxis.Y, _ucsXAxis.Z);
                        WriteTriple(b, 112, _ucsYAxis.X, _ucsYAxis.Y, _ucsYAxis.Z);

                        if (ucsHandle != null)
                        {
                            b.Group(345, ucsHandle);
                        }

                        b.Group(79, ((int)_ucsOrthographic).ToString(CultureInfo.InvariantCulture));
                        b.Group(146, Numbers.Exact(_elevation + 0.0));
                    }
                    else
                    {
                        b.Group(72, "0");
                    }
                }

                if (since2007)
                {
                    b.Group(73, "0");

                    if (wireframe != null)
                    {
                        b.Group(348, wireframe);
                    }
                }
            });

            if (item == null)
            {
                throw new InvalidOperationException("The file has no VIEW table to add the view " + Name + " to.");
            }

            Bind(item);
        }

        /// <summary>Renames the view: its VIEW record's 2.</summary>
        private protected override void Rename(string name)
        {
            DxfSymbolTable.CheckName(name, "value");

            if (IsErased)
            {
                throw new InvalidOperationException("The view " + Name + " is erased, and is not changed.");
            }

            DxfFile file = Item.File;

            foreach (DxfItem other in file.TableItems("VIEW"))
            {
                if (
                    other != Item
                    && !other.IsRemoved
                    && string.Equals(
                        DxfReader.NameOf(file.ValueOf(other, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw new ArgumentException(
                        "The VIEW table has a view named " + name + " already, letters of either case the same.",
                        "value"
                    );
                }
            }

            file.SetValues(Item, new[] { new KeyValuePair<int, string>(2, name) }, Order, false);
        }

        /// <summary>The handle of the visual style 2D Wireframe AutoCAD 2021 points a view at; null where the drawing has none.</summary>
        private static string VisualStyle(DxfFile file)
        {
            string handle = file.HoldsObjects ? file.RootDictionaryHandle() : null;
            DxfItem item = handle == null ? null : file.ObjectItem(handle);
            DxfDBDictionary styles =
                item != null && DxfDBObject.OfObject(item) is DxfDBDictionary root && root.Contains("ACAD_VISUALSTYLE")
                    ? root.GetAt("ACAD_VISUALSTYLE") as DxfDBDictionary
                    : null;
            return styles != null && styles.Contains("2dWireframe") ? styles.GetAt("2dWireframe")?.Handle : null;
        }

        private DxfXrecord Info()
        {
            DxfDBDictionary extension = Item == null ? null : ExtensionDictionary;
            return extension != null && extension.Contains(ViewInfo) ? extension.GetAt(ViewInfo) as DxfXrecord : null;
        }

        private void SetSize(int code, double value, double now, ref double field)
        {
            if (!(Guard.IsFinite(value) && value > 0.0))
            {
                throw new ArgumentException(
                    "A view's height and width are finite numbers above nought: "
                        + value.ToString("R", CultureInfo.InvariantCulture)
                        + " is not.",
                    nameof(value)
                );
            }

            if (Item == null)
            {
                field = value;
            }
            else if (!Same(value, now))
            {
                SetValues(new KeyValuePair<int, string>(code, Numbers.Exact(value)));
            }
        }

        private void SetValues(params KeyValuePair<int, string>[] values)
        {
            if (Item == null)
            {
                foreach (KeyValuePair<int, string> value in values)
                {
                    _made[value.Key] = value.Value;
                }

                return;
            }

            CheckNotErased();
            Item.File.SetValues(Item, values, Order, false);
        }

        private string Made(int code, string otherwise) => _made.TryGetValue(code, out string made) ? made : otherwise;

        // The text of a group of the record, or of the direction, lens, clips and mode of a view not yet added.
        private string Value(int code) => Item == null ? Made(code, null) : Item.File.ValueOf(Item, code);

        private void CheckNotErased()
        {
            if (IsErased)
            {
                throw new InvalidOperationException("The view " + Name + " is erased, and is not changed.");
            }
        }

        private void SetUcsAxis(int code, GeoVector3 value, GeoVector3 now, ref GeoVector3 field, bool isX)
        {
            if (!(Guard.IsFinite(value.X) && Guard.IsFinite(value.Y) && Guard.IsFinite(value.Z)) || value.Length <= 0.0)
            {
                throw new ArgumentException(
                    "An axis has to be a direction of finite numbers and some length: " + value + " is not.",
                    nameof(value)
                );
            }

            if (Item == null)
            {
                field = value;
                _ucsAssociated = true;
                return;
            }

            CheckNotErased();

            if (!IsUcsAssociated)
            {
                Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                WriteFullUcs(
                    UcsOrigin,
                    isX ? value : UcsXAxis,
                    isX ? UcsYAxis : value,
                    UcsOrthographicType,
                    Elevation,
                    UcsHandle
                );
            }
            else if (!(Same(value.X, now.X) && Same(value.Y, now.Y) && Same(value.Z, now.Z)))
            {
                Item.File.Requires(1015, "a view's UCS", "R2000 (AC1015)");
                SetTriple(code, value.X, value.Y, value.Z);
            }
        }

        private void WriteFullUcs(
            GeoPoint3 origin,
            GeoVector3 xAxis,
            GeoVector3 yAxis,
            DxfOrthographicView ortho,
            double elevation,
            string handle
        )
        {
            var groups = new List<KeyValuePair<int, string>>(14)
            {
                new KeyValuePair<int, string>(72, "1"),
                new KeyValuePair<int, string>(110, Numbers.Exact(origin.X + 0.0)),
                new KeyValuePair<int, string>(120, Numbers.Exact(origin.Y + 0.0)),
                new KeyValuePair<int, string>(130, Numbers.Exact(origin.Z + 0.0)),
                new KeyValuePair<int, string>(111, Numbers.Exact(xAxis.X + 0.0)),
                new KeyValuePair<int, string>(121, Numbers.Exact(xAxis.Y + 0.0)),
                new KeyValuePair<int, string>(131, Numbers.Exact(xAxis.Z + 0.0)),
                new KeyValuePair<int, string>(112, Numbers.Exact(yAxis.X + 0.0)),
                new KeyValuePair<int, string>(122, Numbers.Exact(yAxis.Y + 0.0)),
                new KeyValuePair<int, string>(132, Numbers.Exact(yAxis.Z + 0.0)),
            };

            if (handle != null)
            {
                groups.Add(new KeyValuePair<int, string>(345, handle));
            }

            groups.Add(new KeyValuePair<int, string>(79, ((int)ortho).ToString(CultureInfo.InvariantCulture)));
            groups.Add(new KeyValuePair<int, string>(146, Numbers.Exact(elevation + 0.0)));
            SetValues(groups.ToArray());
        }

        private void SetTriple(int code, double x, double y, double z) =>
            SetValues(
                new KeyValuePair<int, string>(code, Numbers.Exact(x + 0.0)),
                new KeyValuePair<int, string>(code + 10, Numbers.Exact(y + 0.0)),
                new KeyValuePair<int, string>(code + 20, Numbers.Exact(z + 0.0))
            );

        // A number of a new view, nought as AutoCAD 2021 writes it.
        private static string Written(double value) => Math.Abs(value) > 0.0 ? Numbers.Exact(value) : "0.0";

        private static void WriteTriple(DxfFile.Builder b, int code, double x, double y, double z)
        {
            b.Group(code, Numbers.Exact(x + 0.0));
            b.Group(code + 10, Numbers.Exact(y + 0.0));
            b.Group(code + 20, Numbers.Exact(z + 0.0));
        }

        private T Triple<T>(int code, double fx, double fy, double fz, Func<double, double, double, T> make)
        {
            bool hasX = Numbers.TryRead(Item.File.ValueOf(Item, code), out double x) && Guard.IsFinite(x);
            bool hasY = Numbers.TryRead(Item.File.ValueOf(Item, code + 10), out double y) && Guard.IsFinite(y);
            bool hasZ = Numbers.TryRead(Item.File.ValueOf(Item, code + 20), out double z) && Guard.IsFinite(z);

            if (!hasX && !hasY && !hasZ)
            {
                return make(fx, fy, fz);
            }

            return make(hasX ? x : 0.0, hasY ? y : 0.0, hasZ ? z : 0.0);
        }

        private static string NormalizeHandle(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            string trimmed = value.Trim();

            if (trimmed == "0")
            {
                return null;
            }

            if (
                !ulong.TryParse(trimmed, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong parsed)
                || parsed == 0
            )
            {
                throw new ArgumentException(
                    "A handle has to be a non-zero hexadecimal number: " + value + " is not.",
                    parameter
                );
            }

            return trimmed.ToUpperInvariant();
        }

        private static string FindUcsHandle(DxfFile file, string name, string parameter)
        {
            foreach (DxfItem record in file.TableItems("UCS"))
            {
                if (
                    !record.IsRemoved
                    && string.Equals(
                        DxfReader.NameOf(file.ValueOf(record, 2) ?? string.Empty),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return record.Handle;
                }
            }

            throw new ArgumentException("The UCS table has no record named " + name + ".", parameter);
        }

        private int Whole(int code, int fallback) =>
            int.TryParse(Value(code)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

        private double Real(int code, double fallback) =>
            Numbers.TryRead(Value(code), out double value) && Guard.IsFinite(value) ? value : fallback;

        private static bool Same(double a, double b) =>
            BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
    }
}
