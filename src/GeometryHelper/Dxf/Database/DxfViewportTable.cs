using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The VPORT table of a DXF file, as AutoCAD's <c>ViewportTable</c>: the tiled viewports of model space, each a
    /// <see cref="DxfViewportTableRecord"/>, in the order of the file, found by name. The viewport model space is shown
    /// through is the first named <c>*Active</c>, <c>db.ViewportTable["*Active"]</c>; a configuration saved by VPORTS Save is
    /// named as it was saved.
    /// </summary>
    /// <remarks>
    /// The records are read and changed in place, and a record made in code is added with <see cref="DxfSymbolTable.Add"/>:
    /// the tiles of one configuration share its name, so two records of one name are taken, as AutoCAD 2021 takes them.
    /// Saving <c>*Active</c> settings on a drawing without one creates the default <c>*Active</c> record.
    /// </remarks>
    public sealed class DxfViewportTable : DxfSymbolTable, IEnumerable<DxfViewportTableRecord>
    {
        private readonly DxfFile _file;

        internal DxfViewportTable(DxfFile file, DxfItem item)
            : base(item)
        {
            _file = file;
        }

        /// <summary>Gets the viewport of a name, letters of either case the same: the first of them where several share it, as the <c>*Active</c> viewports of a model space split in tiles do.</summary>
        /// <param name="key">The name.</param>
        /// <returns>The viewport.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the table has no viewport of the name.</exception>
        public new DxfViewportTableRecord this[string key] => (DxfViewportTableRecord)base[key];

        /// <summary>Gets an enumerator over the viewports, in the order of the file.</summary>
        /// <returns>The enumerator.</returns>
        public new IEnumerator<DxfViewportTableRecord> GetEnumerator()
        {
            foreach (DxfItem item in _file.TableItems("VPORT").ToArray())
            {
                if (!item.IsRemoved)
                {
                    yield return DxfViewportTableRecord.Of(item);
                }
            }
        }

        IEnumerator<DxfViewportTableRecord> IEnumerable<DxfViewportTableRecord>.GetEnumerator() => GetEnumerator();

        private protected override IEnumerable<DxfSymbolTableRecord> Records()
        {
            foreach (DxfViewportTableRecord record in this)
            {
                yield return record;
            }
        }

        // The *Active viewports are named with a * no other record's name may have.
        private protected override bool IsAnonymousName(string name) =>
            string.Equals(name, "*Active", StringComparison.OrdinalIgnoreCase);

        private protected override bool SharesNames => true;

        private protected override void AddRecord(DxfSymbolTableRecord record)
        {
            if (!(record is DxfViewportTableRecord viewport))
            {
                throw new ArgumentException(
                    "The VPORT table takes a DxfViewportTableRecord, and was given a " + record.GetType().Name + ".",
                    "value"
                );
            }

            // A drawing with no VPORT table is given one, with the *Active every drawing of AutoCAD's has.
            if (_file.TableItem("VPORT") == null)
            {
                EnsureActive();
            }

            viewport.AddTo(_file);
        }

        /// <summary>
        /// Returns the first <c>*Active</c> viewport record, creating the <c>VPORT</c> table (and <c>TABLES</c> section
        /// when absent) and the default <c>*Active</c> record of a new <see cref="DxfDatabase"/> (<c>acadiso.dwt</c>:
        /// UCSICON 3, plan view, snap and grid 10, circle zoom 1000) when the drawing has none.
        /// </summary>
        internal DxfViewportTableRecord EnsureActive()
        {
            foreach (DxfViewportTableRecord record in this)
            {
                if (string.Equals(record.Name, "*Active", StringComparison.OrdinalIgnoreCase))
                {
                    return record;
                }
            }

            return DxfViewportTableRecord.Of(_file.AddActiveViewport());
        }
    }

    /// <summary>
    /// A tiled viewport of model space, as AutoCAD's <c>ViewportTableRecord</c>, read from its VPORT record: the UCS icon,
    /// snap and grid AutoCAD keeps there for the drawing, UCSICON, SNAPMODE, GRIDMODE, SNAPUNIT, GRIDUNIT, SNAPBASE,
    /// SNAPANG, SNAPSTYL, SNAPISOPAIR, GRIDDISPLAY and GRIDMAJOR of the <c>*Active</c> viewport.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 opened a drawing whose <c>*Active</c> has the groups 74 of 0 to 3 (bit 1 on, bit 2 at origin), 75 and 76
    /// of 1, 14 and 24 of 2.5 and 5, 15 and 25 of 10 and 20, 13 and 23 of 1 and 2, 50 of 15, 60 of 5 and 61 of 7 with
    /// UCSICON matching 74, SNAPMODE 1, GRIDMODE 1, SNAPUNIT (2.5, 5), GRIDUNIT (10, 20), SNAPBASE (1, 2), SNAPANG 15
    /// degrees, GRIDDISPLAY 5 and GRIDMAJOR 7; one with no group 74 with UCSICON 1 (on, not at origin) and one with none of
    /// 60 and 61 with GRIDDISPLAY 3 and GRIDMAJOR 5, which these properties give too. A setter writes its groups in place,
    /// every other group kept, so that the drawing saved keeps the value, as AutoCAD saves it; a setter given the value its
    /// getter gives changes nothing.
    /// </remarks>
    public sealed class DxfViewportTableRecord : DxfSymbolTableRecord
    {
        // The groups of AcDbViewportTableRecord in the order AutoCAD 2021 gives them, after AcDbSymbolTableRecord.
        private static readonly IReadOnlyList<int> Order = Array.AsReadOnly(
            new[]
            {
                100,
                100,
                2,
                70,
                10,
                20,
                11,
                21,
                12,
                22,
                13,
                23,
                14,
                24,
                15,
                25,
                16,
                26,
                36,
                17,
                27,
                37,
                40,
                41,
                42,
                43,
                44,
                50,
                51,
                71,
                72,
                73,
                74,
                75,
                76,
                77,
                78,
                281,
                65,
                110,
                120,
                130,
                111,
                121,
                131,
                112,
                122,
                132,
                79,
                146,
                345,
                346,
                348,
                60,
                61,
                292,
                282,
                141,
                142,
                63,
                421,
                431,
                332,
                333,
                361,
            }
        );

        /// <summary>
        /// The default groups of a newly created <c>*Active</c> VPORT record (after handle, owner and subclass markers):
        /// the defaults of a drawing <see cref="DxfDatabase"/> makes (<c>acadiso.dwt</c>: UCSICON 3, plan view, snap and
        /// grid spacing 10, circle zoom 1000 as measured in AutoCAD 2021).
        /// </summary>
        internal static readonly IReadOnlyList<KeyValuePair<int, string>> DefaultActiveGroups = Array.AsReadOnly(
            new[]
            {
                new KeyValuePair<int, string>(2, "*Active"),
                new KeyValuePair<int, string>(70, "0"),
                new KeyValuePair<int, string>(10, "0"),
                new KeyValuePair<int, string>(20, "0"),
                new KeyValuePair<int, string>(11, "1"),
                new KeyValuePair<int, string>(21, "1"),
                new KeyValuePair<int, string>(12, "0"),
                new KeyValuePair<int, string>(22, "0"),
                new KeyValuePair<int, string>(13, "0"),
                new KeyValuePair<int, string>(23, "0"),
                new KeyValuePair<int, string>(14, "10"),
                new KeyValuePair<int, string>(24, "10"),
                new KeyValuePair<int, string>(15, "10"),
                new KeyValuePair<int, string>(25, "10"),
                new KeyValuePair<int, string>(16, "0"),
                new KeyValuePair<int, string>(26, "0"),
                new KeyValuePair<int, string>(36, "1"),
                new KeyValuePair<int, string>(17, "0"),
                new KeyValuePair<int, string>(27, "0"),
                new KeyValuePair<int, string>(37, "0"),
                new KeyValuePair<int, string>(40, "10"),
                new KeyValuePair<int, string>(41, "1"),
                new KeyValuePair<int, string>(42, "50"),
                new KeyValuePair<int, string>(43, "0"),
                new KeyValuePair<int, string>(44, "0"),
                new KeyValuePair<int, string>(50, "0"),
                new KeyValuePair<int, string>(51, "0"),
                new KeyValuePair<int, string>(71, "0"),
                new KeyValuePair<int, string>(72, "1000"),
                new KeyValuePair<int, string>(73, "1"),
                new KeyValuePair<int, string>(74, "3"),
                new KeyValuePair<int, string>(75, "0"),
                new KeyValuePair<int, string>(76, "0"),
                new KeyValuePair<int, string>(77, "0"),
                new KeyValuePair<int, string>(78, "0"),
            }
        );

        /// <summary>The extra R2000+ groups of a default <c>*Active</c> VPORT record (render mode, UCS per viewport and world UCS).</summary>
        internal static readonly IReadOnlyList<KeyValuePair<int, string>> DefaultActiveGroupsR2000 = Array.AsReadOnly(
            new[]
            {
                new KeyValuePair<int, string>(281, "0"),
                new KeyValuePair<int, string>(65, "1"),
                new KeyValuePair<int, string>(110, "0.0"),
                new KeyValuePair<int, string>(120, "0.0"),
                new KeyValuePair<int, string>(130, "0.0"),
                new KeyValuePair<int, string>(111, "1.0"),
                new KeyValuePair<int, string>(121, "0.0"),
                new KeyValuePair<int, string>(131, "0.0"),
                new KeyValuePair<int, string>(112, "0.0"),
                new KeyValuePair<int, string>(122, "1.0"),
                new KeyValuePair<int, string>(132, "0.0"),
                new KeyValuePair<int, string>(79, "0"),
                new KeyValuePair<int, string>(146, "0.0"),
            }
        );

        // The groups of a viewport made in code, until it is added to the VPORT table.
        private readonly Dictionary<int, string> _made;

        /// <summary>
        /// Initializes a viewport made in code, as AutoCAD's <c>new ViewportTableRecord()</c>, to be given its
        /// <see cref="DxfSymbolTableRecord.Name"/> and added to the <see cref="DxfViewportTable"/>: the whole screen, from
        /// (0, 0) to (1, 1), looking down Z at the origin with a lens of 50, 1 high and 1 wide, the UCS icon on, the snap 1
        /// by 1, not shown.
        /// </summary>
        /// <remarks>A configuration of two tiles side by side is two records of one name, the left from (0, 0) to (0.5, 1), the right from (0.5, 0) to (1, 1).</remarks>
        public DxfViewportTableRecord()
        {
            _made = new Dictionary<int, string>();

            foreach (KeyValuePair<int, string> group in DefaultActiveGroups.Concat(DefaultActiveGroupsR2000))
            {
                _made[group.Key] = group.Value;
            }

            // As AutoCAD 2021's new record, rather than the *Active of a new drawing.
            foreach (int code in new[] { 14, 24 })
            {
                _made[code] = "1";
            }

            foreach (int code in new[] { 15, 25 })
            {
                _made[code] = "0";
            }

            _made[40] = "1";
            _made[60] = "3";
            _made[61] = "5";
            _made[72] = "100";
            _made[74] = "1";
        }

        private DxfViewportTableRecord(DxfItem item)
            : base(item) { }

        /// <summary>Gets or sets where the tile's lower left corner is on the screen (groups 10, 20), from (0, 0) to (1, 1), as AutoCAD's <c>LowerLeftCorner</c>.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not from 0 to 1, which AutoCAD's AUDIT takes out.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoPoint2 LowerLeftCorner
        {
            get => new GeoPoint2(Real(10, 0.0), Real(20, 0.0));
            set
            {
                CheckCorner(value);
                SetPoint(10, 20, value, LowerLeftCorner);
            }
        }

        /// <summary>Gets or sets where the tile's upper right corner is on the screen (groups 11, 21), as AutoCAD's <c>UpperRightCorner</c>.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not from 0 to 1, which AutoCAD's AUDIT takes out.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoPoint2 UpperRightCorner
        {
            get => new GeoPoint2(Real(11, 1.0), Real(21, 1.0));
            set
            {
                CheckCorner(value);
                SetPoint(11, 21, value, UpperRightCorner);
            }
        }

        /// <summary>Gets or sets the point at the centre of what the viewport shows (groups 12, 22), as AutoCAD's <c>CenterPoint</c>, in display coordinates.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoPoint2 CenterPoint
        {
            get => new GeoPoint2(Real(12, 0.0), Real(22, 0.0));
            set => SetPoint(12, 22, value, CenterPoint);
        }

        /// <summary>Gets or sets the height of what the viewport shows (group 40), as AutoCAD's <c>Height</c>; its <see cref="Width"/> is kept.</summary>
        /// <exception cref="ArgumentException">Thrown when the height set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public double Height
        {
            get => Real(40, 1.0);
            set
            {
                CheckSize(value);

                if (!Same(value, Height))
                {
                    // The record holds the width over the height (41), written anew so that the width stays.
                    double width = Width;
                    SetValues(
                        new KeyValuePair<int, string>(40, Numbers.Exact(value)),
                        new KeyValuePair<int, string>(41, Numbers.Exact(width / value))
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets the width of what the viewport shows, as AutoCAD's <c>Width</c>: the record holds it over the height
        /// (group 41), so a viewport 10 high and 30 wide writes 3.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the width set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public double Width
        {
            get => Real(41, 1.0) * Height;
            set
            {
                CheckSize(value);

                if (!Same(value, Width))
                {
                    SetValues(new KeyValuePair<int, string>(41, Numbers.Exact(value / Height)));
                }
            }
        }

        /// <summary>Gets or sets the target the viewport looks at (groups 17, 27, 37), as AutoCAD's <c>Target</c>, in world coordinates.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoPoint3 Target
        {
            get => new GeoPoint3(Real(17, 0.0), Real(27, 0.0), Real(37, 0.0));
            set
            {
                if (!value.IsValid)
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                if (!(Same(value.X, Target.X) && Same(value.Y, Target.Y) && Same(value.Z, Target.Z)))
                {
                    SetTriple(17, value.X, value.Y, value.Z);
                }
            }
        }

        /// <summary>Gets or sets the direction the viewport looks from towards its target (groups 16, 26, 36), as AutoCAD's <c>ViewDirection</c>; Z where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when the direction set has no length or is not finite.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoVector3 ViewDirection
        {
            get => new GeoVector3(Real(16, 0.0), Real(26, 0.0), Real(36, 1.0));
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
                    SetTriple(16, value.X, value.Y, value.Z);
                }
            }
        }

        /// <summary>Gets or sets the twist of the view about its direction (group 51, written in degrees), as AutoCAD's <c>ViewTwist</c>, in radians.</summary>
        /// <exception cref="ArgumentException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public double ViewTwist
        {
            get => Real(51, 0.0) * Math.PI / 180.0;
            set
            {
                double degrees = value * 180.0 / Math.PI;
                Guard.Argument(Guard.IsFinite(degrees), nameof(value), "A view's twist is a finite number of radians.");

                if (!Same(value, ViewTwist))
                {
                    SetValues(new KeyValuePair<int, string>(51, Numbers.Exact(degrees + 0.0)));
                }
            }
        }

        /// <summary>Gets or sets whether a plan view of the UCS follows a change of it (bit 8 of group 71), as AutoCAD's <c>UcsFollowMode</c> and UCSFOLLOW.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool UcsFollowMode
        {
            get => (Whole(71, 0) & 8) != 0;
            set => SetMode(8, value);
        }

        /// <summary>Gets or sets the length of the lens of a perspective view (group 42), as AutoCAD's <c>LensLength</c>, in millimetres; 50 where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when the length set is not a finite number above nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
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
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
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
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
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
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool PerspectiveEnabled
        {
            get => (Whole(71, 0) & 1) != 0;
            set => SetMode(1, value);
        }

        /// <summary>Gets or sets whether the view is clipped at the front (bit 2 of group 71), as AutoCAD's <c>FrontClipEnabled</c> and VIEWMODE 2.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool FrontClipEnabled
        {
            get => (Whole(71, 0) & 2) != 0;
            set => SetMode(2, value);
        }

        /// <summary>Gets or sets whether the view is clipped at the back (bit 4 of group 71), as AutoCAD's <c>BackClipEnabled</c> and VIEWMODE 4.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool BackClipEnabled
        {
            get => (Whole(71, 0) & 4) != 0;
            set => SetMode(4, value);
        }

        /// <summary>
        /// Gets or sets whether the front clipping plane is at the eye, its distance not read (bit 16 of group 71 off), as
        /// AutoCAD's <c>FrontClipAtEye</c> and VIEWMODE 16; true where the record gives none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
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

        // AUDIT sets a tile with a corner off the screen to the whole of it: "Tilemode Viewport Corners Invalid".
        private static void CheckCorner(GeoPoint2 corner)
        {
            if (!(corner.X >= 0.0 && corner.X <= 1.0 && corner.Y >= 0.0 && corner.Y <= 1.0))
            {
                throw new ArgumentException(
                    "A tile's corner is on the screen, from (0, 0) to (1, 1): " + corner + " is not.",
                    "value"
                );
            }
        }

        private static void CheckSize(double value)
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
        }

        private void SetPoint(int codeX, int codeY, GeoPoint2 value, GeoPoint2 now)
        {
            if (!(Guard.IsFinite(value.X) && Guard.IsFinite(value.Y)))
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }

            if (!(Same(value.X, now.X) && Same(value.Y, now.Y)))
            {
                SetValues(
                    new KeyValuePair<int, string>(codeX, Numbers.Exact(value.X + 0.0)),
                    new KeyValuePair<int, string>(codeY, Numbers.Exact(value.Y + 0.0))
                );
            }
        }

        private void SetTriple(int code, double x, double y, double z) =>
            SetValues(
                new KeyValuePair<int, string>(code, Numbers.Exact(x + 0.0)),
                new KeyValuePair<int, string>(code + 10, Numbers.Exact(y + 0.0)),
                new KeyValuePair<int, string>(code + 20, Numbers.Exact(z + 0.0))
            );

        /// <summary>Writes the viewport made in code into a file's VPORT table, and stands for its record from then on.</summary>
        internal void AddTo(DxfFile file)
        {
            if (!(LowerLeftCorner.X < UpperRightCorner.X && LowerLeftCorner.Y < UpperRightCorner.Y))
            {
                throw new ArgumentException(
                    "A tile's lower left corner is below and left of its upper right one: "
                        + LowerLeftCorner
                        + " and "
                        + UpperRightCorner
                        + " are not.",
                    "value"
                );
            }

            bool since2000 = file.Supports(1015);
            bool since2007 = file.Supports(1021);

            // A grid set in no drawing is not left out in silence.
            if (!since2007 && (GridDisplay != 3 || GridMajor != 5))
            {
                file.Requires(1021, "GRIDDISPLAY and GRIDMAJOR", "R2007 (AC1021)");
            }

            DxfItem item = file.AddTableRecord("VPORT", "AcDbViewportTableRecord", b =>
            {
                b.Group(2, Name);
                b.Group(70, "0");

                foreach (int code in Order.Skip(4))
                {
                    bool later = code == 281 || code == 65 || code == 79 || code == 146 || (code >= 110 && code < 140);

                    if ((since2000 || !later) && (since2007 || (code != 60 && code != 61)) && _made.ContainsKey(code))
                    {
                        b.Group(code, _made[code]);
                    }
                }
            });

            if (item == null)
            {
                throw new InvalidOperationException("The file has no VPORT table to add the viewport " + Name + " to.");
            }

            Bind(item);
        }

        /// <summary>
        /// Gets or sets whether the UCS icon is shown (bit 1 of group 74), as AutoCAD's <c>IconEnabled</c> and bit 1 of
        /// UCSICON; on where the record gives no group 74, as AutoCAD 2021 reads such a drawing.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool IconEnabled
        {
            get => (Whole(74, 1) & 1) != 0;
            set => SetIconBit(1, value);
        }

        /// <summary>
        /// Gets or sets whether the UCS icon is drawn at the UCS origin where in view (bit 2 of group 74), as AutoCAD's
        /// <c>IconAtOrigin</c> and bit 2 of UCSICON; off where the record gives no group 74, as AutoCAD 2021 reads such a
        /// drawing.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool IconAtOrigin
        {
            get => (Whole(74, 1) & 2) != 0;
            set => SetIconBit(2, value);
        }

        /// <summary>Gets or sets whether the snap is on (group 75 of 1), as AutoCAD's <c>SnapEnabled</c> and SNAPMODE; off where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool SnapEnabled
        {
            get => Whole(75, 0) != 0;
            set => SetWhole(75, value ? 1 : 0, SnapEnabled ? 1 : 0);
        }

        /// <summary>Gets or sets whether the grid is shown (group 76 of 1), as AutoCAD's <c>GridEnabled</c> and GRIDMODE; off where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool GridEnabled
        {
            get => Whole(76, 0) != 0;
            set => SetWhole(76, value ? 1 : 0, GridEnabled ? 1 : 0);
        }

        /// <summary>
        /// Gets or sets the spacing of the snap across and up (groups 14 and 24), as AutoCAD's <c>SnapIncrements</c> and
        /// SNAPUNIT; 10 by 10 where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a spacing set is not a finite number above nought, as SNAPUNIT takes none.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoVector2 SnapIncrements
        {
            get => new GeoVector2(Real(14, 10.0), Real(24, 10.0));
            set => SetPair(14, 24, value.X, value.Y, SnapIncrements.X, SnapIncrements.Y, false);
        }

        /// <summary>
        /// Gets or sets the spacing of the grid across and up (groups 15 and 25), as AutoCAD's <c>GridIncrements</c> and
        /// GRIDUNIT; 10 by 10 where the record gives none. Nought along an axis takes the snap's spacing there, as GRIDUNIT of
        /// nought does.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a spacing set is not a finite number, or is below nought.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoVector2 GridIncrements
        {
            get => new GeoVector2(Real(15, 10.0), Real(25, 10.0));
            set => SetPair(15, 25, value.X, value.Y, GridIncrements.X, GridIncrements.Y, true);
        }

        /// <summary>Gets or sets the point the snap and the grid are laid from (groups 13 and 23), as AutoCAD's <c>SnapBase</c> and SNAPBASE; the origin where the record gives none.</summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public GeoPoint2 SnapBase
        {
            get => new GeoPoint2(Real(13, 0.0), Real(23, 0.0));
            set
            {
                if (!(Guard.IsFinite(value.X) && Guard.IsFinite(value.Y)))
                {
                    throw new ArgumentException(
                        "A point has to be of finite numbers: " + value + " is not.",
                        nameof(value)
                    );
                }

                GeoPoint2 now = SnapBase;

                if (!(Same(value.X, now.X) && Same(value.Y, now.Y)))
                {
                    SetValues(
                        new KeyValuePair<int, string>(13, Numbers.Exact(value.X + 0.0)),
                        new KeyValuePair<int, string>(23, Numbers.Exact(value.Y + 0.0))
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets the angle the snap and the grid are turned by (group 50, written in degrees), as AutoCAD's
        /// <c>SnapAngle</c> and SNAPANG, in radians; nought where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the angle set is not a finite number.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public double SnapAngle
        {
            get => Real(50, 0.0) * Math.PI / 180.0;
            set
            {
                double degrees = value * 180.0 / Math.PI;

                if (!Guard.IsFinite(value) || !Guard.IsFinite(degrees))
                {
                    throw new ArgumentException(
                        "An angle has to be a finite number: "
                            + value.ToString("R", CultureInfo.InvariantCulture)
                            + " is not.",
                        nameof(value)
                    );
                }

                if (!Same(value, SnapAngle))
                {
                    SetValues(new KeyValuePair<int, string>(50, Numbers.Exact(degrees + 0.0)));
                }
            }
        }

        /// <summary>Gets or sets whether the snap is isometric (group 77 of 1), as AutoCAD's <c>IsometricSnapEnabled</c> and SNAPSTYL of 1; rectangular where the record gives none.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public bool IsometricSnapEnabled
        {
            get => Whole(77, 0) != 0;
            set => SetWhole(77, value ? 1 : 0, IsometricSnapEnabled ? 1 : 0);
        }

        /// <summary>
        /// Gets or sets the isometric plane the snap works in (group 78), as AutoCAD's <c>SnapPair</c> and SNAPISOPAIR: 0 left,
        /// 1 top, 2 right; 0 where the record gives none.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the plane set is not 0, 1 or 2.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the viewport is erased.</exception>
        public int SnapPair
        {
            get => Whole(78, 0);
            set
            {
                if (value < 0 || value > 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "SNAPISOPAIR is 0, 1 or 2.");
                }

                SetWhole(78, value, SnapPair);
            }
        }

        /// <summary>
        /// Gets or sets how the grid is shown (group 60), as AutoCAD's GRIDDISPLAY: 1 beyond the limits, 2 adaptive, 4
        /// subdivided below its spacing when zoomed in, 8 following the dynamic UCS; 3 where the record gives none, as
        /// AutoCAD 2021 reads such a drawing. The group came with R2007 (AC1021).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value set is not 0 to 15.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file older than R2007, or the viewport is erased.</exception>
        public int GridDisplay
        {
            get => Whole(60, 3);
            set => SetSince2007(60, value, 0, 15, GridDisplay, "GRIDDISPLAY");
        }

        /// <summary>
        /// Gets or sets how many minor lines of the grid go to a major one (group 61), as AutoCAD's <c>GridMajor</c> and GRIDMAJOR;
        /// 5 where the record gives none, as AutoCAD 2021 reads such a drawing. The group came with R2007 (AC1021).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value set is not 1 to 100.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file older than R2007, or the viewport is erased.</exception>
        public int GridMajor
        {
            get => Whole(61, 5);
            set => SetSince2007(61, value, 1, 100, GridMajor, "GRIDMAJOR");
        }

        /// <summary>The object of a VPORT record, made once.</summary>
        internal static DxfViewportTableRecord Of(DxfItem item) =>
            item.Wrapper as DxfViewportTableRecord
            ?? (DxfViewportTableRecord)item.KeepWrapper(new DxfViewportTableRecord(item));

        private void SetSince2007(int code, int value, int least, int most, int now, string name)
        {
            if (value < least || value > most)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    name
                        + " is "
                        + least.ToString(CultureInfo.InvariantCulture)
                        + " to "
                        + most.ToString(CultureInfo.InvariantCulture)
                        + "."
                );
            }

            if (value != now)
            {
                Item?.File.Requires(1021, name, "R2007 (AC1021)");
                SetWhole(code, value, now);
            }
        }

        private void SetPair(int codeX, int codeY, double x, double y, double nowX, double nowY, bool noughtTaken)
        {
            foreach (double v in new[] { x, y })
            {
                if (!Guard.IsFinite(v) || v < 0.0 || (v == 0.0 && !noughtTaken))
                {
                    throw new ArgumentException(
                        "A spacing has to be a finite number "
                            + (noughtTaken ? "not below" : "above")
                            + " nought: "
                            + v.ToString("R", CultureInfo.InvariantCulture)
                            + " is not.",
                        "value"
                    );
                }
            }

            if (!(Same(x, nowX) && Same(y, nowY)))
            {
                SetValues(
                    new KeyValuePair<int, string>(codeX, Numbers.Exact(x + 0.0)),
                    new KeyValuePair<int, string>(codeY, Numbers.Exact(y + 0.0))
                );
            }
        }

        private void SetIconBit(int bit, bool on)
        {
            int now = Whole(74, 1);
            SetWhole(74, on ? now | bit : now & ~bit, now);
        }

        private void SetWhole(int code, int value, int now)
        {
            if (value != now)
            {
                SetValues(new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>
        /// Renames the one viewport: its VPORT record's 2. The tiles of one configuration share a name, so no other record is
        /// asked for its name; a caller renaming a whole configuration renames each of its tiles.
        /// </summary>
        private protected override void Rename(string name)
        {
            DxfSymbolTable.CheckName(name, "value");

            if (IsErased)
            {
                throw new InvalidOperationException("The viewport " + Name + " is erased, and is not changed.");
            }

            Item.File.SetValues(Item, new[] { new KeyValuePair<int, string>(2, name) }, Order, false);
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

            if (IsErased)
            {
                throw new InvalidOperationException("The viewport " + Name + " is erased, and is not changed.");
            }

            Item.File.SetValues(Item, values, Order, false);
        }

        // The text of a group of the record, or of a viewport not yet added.
        private string Value(int code) =>
            Item != null ? Item.File.ValueOf(Item, code)
            : _made.TryGetValue(code, out string made) ? made
            : null;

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
