using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One dynamic property of an INSERT of a dynamic block, as AutoCAD's <c>DynamicBlockReferenceProperty</c> gives it: the
    /// name a parameter of the block shows it by, its value for this INSERT as AutoCAD saved it, and the values it may take.
    /// The value of a linear, XY, polar, point, rotation, flip, visibility or lookup parameter, in a block of the actions the library
    /// writes or of the stretches and moves AutoCAD's Block Editor writes besides, is set as AutoCAD sets it
    /// (<see cref="Value"/>); the others are read only.
    /// </summary>
    /// <remarks>
    /// The INSERT of a door whose linear parameter Width AutoCAD stretched from 900 to 1 000 gives the property Width, of the
    /// value 1 000.0 (a <see cref="double"/>), <see cref="DxfDynamicBlockReferencePropertyUnitsType.Distance"/>, and
    /// <see cref="GetAllowedValues"/> 800, 900 and 1 000 where the parameter keeps that list. See
    /// <see cref="DxfBlockReference.DynamicBlockReferencePropertyCollection"/> for what each kind of parameter gives.
    /// </remarks>
    public sealed class DxfDynamicBlockReferenceProperty
    {
        // The kind of value of the property Origin, a point: AutoCAD's DwgDataType.Point3d.
        private const short OriginTypeCode = 12;

        private readonly object[] _allowed;
        private object _value;

        // The INSERT, the id of the parameter's node and which of its values the property is (0, or 1 for the y of a point or an
        // XY parameter), for a property whose value is set; null for one that is read only.
        private DxfBlockReference _insert;
        private string _node;
        private int _part;

        // Whether the property is set though it reads as read only: see ReadsReadOnly.
        private bool _settable;

        /// <summary>A property read from a parameter, its allowed values kept as given.</summary>
        internal DxfDynamicBlockReferenceProperty(
            string name,
            string description,
            object value,
            short typeCode,
            DxfDynamicBlockReferencePropertyUnitsType units,
            bool readOnly,
            object[] allowed
        )
        {
            PropertyName = name;
            Description = description;
            _value = value;
            PropertyTypeCode = typeCode;
            UnitsType = units;
            ReadOnly = readOnly;
            _allowed = allowed;
        }

        /// <summary>
        /// Gets the name the property is shown by, as AutoCAD's <c>PropertyName</c>: the label of its parameter, Width for a
        /// linear parameter labelled so; a point parameter's label with " X" and " Y" after it, Anchor X and Anchor Y.
        /// </summary>
        public string PropertyName { get; }

        /// <summary>
        /// Gets or sets the property's value for this INSERT, as AutoCAD's <c>Value</c>: a <see cref="double"/> for a length or
        /// an angle (in radians), a <see cref="short"/> for the state of a flip (0 not flipped, 1 flipped), a <see cref="string"/>
        /// for a visibility state or a value looked up, a <see cref="GeoPoint3"/> for the Origin of a parameter, its base point in
        /// the block's coordinates (set to a point of the file's coordinates, as AutoCAD sets it: see below).
        /// </summary>
        /// <value>
        /// <para>
        /// Set, as AutoCAD's <c>Value</c> sets it, on the distance of a linear parameter, the distances of an XY parameter, the
        /// distance and the angle of a polar parameter, the position of a point parameter, the angle of a rotation parameter,
        /// the state of a flip parameter, the state of a visibility parameter and the label of a lookup parameter, in a block of
        /// those, of alignment and base point parameters, and of the stretch, polar stretch, move, scale, rotate, flip, array and
        /// lookup actions the library writes
        /// (<see cref="DxfBlockTableRecord.AddStretchAction(DxfBlockLinearParameter, GeometryHelper.Geometry.GeoPoint2, GeometryHelper.Geometry.GeoPoint2, System.Collections.Generic.IEnumerable{DxfEntity})"/>
        /// and the others), and of the stretches and moves AutoCAD's Block Editor writes besides: tied to a parameter's base
        /// grip, carrying other linear parameters, moving attribute definitions. The value is taken to the parameter's value set, then the block worked out at the values of all its
        /// properties, the copy written as AutoCAD writes it, and the value read back. A Width of the rectangle 100 by 50 set to
        /// 200 moves the right edge to x = 200 in the copy, as AutoCAD 2021 moved it; a Mark set to Tick shows the tick and hides
        /// the cross; an Angle set to Math.PI / 2 turns the entities of its rotate action a quarter turn about its base point.
        /// </para>
        /// <para>
        /// The actions are worked out in the order they were added: stretches in a row are summed point by point (a line's ends,
        /// a polyline's vertices; an arc held by one end has that end moved and keeps the height of its middle off its chord,
        /// as AutoCAD 2021 kept it; an arc held by both ends, a circle, a text, a multiline text or an INSERT held moves whole),
        /// a move moves its entities whole by the change of the point it follows (the end point of a linear or an XY parameter,
        /// the position of a point parameter), each times its distance multiplier and turned by its angle offset; a scale scales
        /// them alike about the base point of its linear parameter by the distance over the block's own, a rotate turns them
        /// about the base point of its rotation parameter by the angle less the block's own, and a flip mirrors them about its
        /// reflection line while the state is 1. A polar stretch turns its entities about the base point of its polar parameter
        /// by the angle less the block's own, and moves the points it holds in its frame besides along the parameter's line by
        /// the distance less the block's own, as AutoCAD 2021 drew it (plugin D25): a pointer from (0, 0) to (100, 0) held by
        /// its tip, set to 150 and a quarter turn, runs to (0, 150), and an entity it turns only turns alone; an entity of one
        /// point held, an arc held by both ends and an entity its selection names holding no point turn and move whole. Then
        /// each array copies its entities, as many as its spacing goes whole into
        /// the distance, one at least: a Length of 250 of a post every 60 shows four posts; an array of an XY parameter copies
        /// in rows and columns, and nothing where either count is nought, as AutoCAD 2021 drew it (plugin v21). A move listing
        /// its own parameter's grip among what it moves, as AutoCAD's point sample does, moves its entities alone. A stretch or
        /// a move following a parameter's base point (BaseXDelta and BaseYDelta, tied to its base grip) moves nothing, as a
        /// value set moves the end point only. A move holding another linear parameter carries it, as AutoCAD's Block Editor
        /// writes such a move (the parameters' node ids after the count 70 of its head): the parameter's base point and end point
        /// move by the move, its grips with them, its distance kept, and its own actions do not follow its being carried (it
        /// chains none); a frame whose Depth of 60 from (40, 60) down to (40, 0) is set to 100 carries Bottom from
        /// (0, 0)-(100, 0) to (0, -40)-(100, -40), still 100, and keeps it there when Bottom is set next. An attribute
        /// definition a move holds moves in the copy, and each ATTRIB of the INSERT of its tag moves by the change of that
        /// move, carried by the INSERT's placing, keeping a place the user gave it: Mark X set from 20 to 30 on an INSERT
        /// turned a quarter turn at the scale 2 moves the ATTRIB 20 along y in the world. A lookup set
        /// to a row's label sets the properties of its input columns to the row's values; any property set, the lookup set
        /// too, each lookup reads the label of the first row of the values then, or its label of no match, Custom as the
        /// library writes it: set to a row of the values of a row above it, it reads that row's label, as AutoCAD 2021 read
        /// Small after Twin was set, a row of Small's values further down (plugin D25b).
        /// </para>
        /// <para>
        /// A distance or a position is a number (a <see cref="double"/>, or a whole number taken as one); a linear distance is
        /// taken, as AutoCAD 2021 took it (plugins v17 to v20), to the nearest step of an increment set, a tie between two steps
        /// to the step below (85 to 80 and 95 to 90 of 50 to 300 by 10 for an own 100), the steps counted from the block's own
        /// distance (check G40), within the minimum and the maximum (400 to 300), though a value up to the maximum goes to the
        /// nearest step past it too; to the nearest of a list, a tie to the block's own value where it is one of the two, else to
        /// the one written first, the lesser of a list written from the least up, whatever the value the property had: of 50,
        /// 100 ... 300, 75 and 125 go to 100 and 175 to 150 for an own 100, 125 to 100 and 225 to 250 for an own 250, as
        /// AutoCAD 2021 took all 358 ties of lists of 3 to 6 values of a linear, an XY and a polar parameter, from every value
        /// before and in two sessions alike (plugin D25b); and is kept as given where the parameter has no set. A distance of
        /// an XY or a polar parameter is taken so too. A distance or a position of an INSERT
        /// scaled by 2 is twice the block's, as it is read. A linear distance below nought is refused, and nought is taken
        /// unless a scale action follows the parameter. A constraint distance below nought leaves the parameter as it was, and
        /// nought is taken but for a radius and a diameter, as AutoCAD 2021 took them (check C47); a flipped one standing at nought is not set again until flipped back.
        /// An XY distance below nought leaves the parameter as it was; one of its distances that is nought is set by a value
        /// below nought alone, taken without its sign, and left by one above. A polar distance of nought leaves it too, and one below nought turns it by half a turn and is taken
        /// without its sign: -30 set on a Reach of 90 at no angle reads 30 at pi. All as AutoCAD 2021 did (check G40). An
        /// angle is a number of radians, taken into a turn, from nought up to 2 pi, and to the value set of a
        /// rotation or a polar parameter round the circle, as AutoCAD 2021 took it (plugin D25): to the nearest of a list, 338
        /// degrees to 0 of 0, 90, 180 and 270; outside a minimum and a maximum to the one nearer round the circle, 300 degrees to
        /// 0 of 0 to 90; within them to the nearest step of an increment, 40 to 45 of steps of 15. A tie goes to the value
        /// behind the angle asked, clockwise, 22.5 degrees to 15 and 315 to 270: AutoCAD's own choice followed its rounding, the
        /// step behind in 26 of 58 ties of steps of 15 degrees, and the value behind in 23 of 32 of the list above, 135 degrees
        /// going to 180 each time. A flip state is a whole number, 0 or 1, and reads
        /// back as a <see cref="short"/>. A visibility state is one of the parameter's, by its name, letters of either case the
        /// same, and reads back as the parameter names it; so is a lookup's label, one of a row of its table, a label given
        /// exactly first, else trimmed, and reads back as the table holds it, a space after it kept, as AutoCAD 2021 read
        /// "Size 6 " of its lookup sample (plugin v21).
        /// </para>
        /// <para>
        /// A block properties table (Block Table1) is set to the index of a row, a whole number, as AutoCAD 2021 set it (plugin
        /// D26): each parameter's column takes the row's value, in the block's units (twice it on an INSERT scaled by 2), an
        /// angle taken into a turn; each user parameter's column its value; the INSERT's attribute of each attribute
        /// definition's column its text, the plate's MARK P200 for the row 1; an empty cell leaves its column as it is. It reads
        /// back the index of the first row of the values then. A user parameter of text is set to a string, one of a real to a
        /// number. Any other property set leaving no row matched gives each user parameter of a column its value of no match,
        /// as AutoCAD read Spaces Custom once Width was set off the rows of its Parking sample; a user parameter set keeps the
        /// value given.
        /// </para>
        /// <para>
        /// A horizontal, a vertical or a radial constraint parameter is set by solving the block's geometric and dimensional
        /// constraints, kept in the associative network of its BLOCK_RECORD, as AutoCAD 2021 solved its Dynamic Blocks samples
        /// (plugins D27, D27b): the distance taken to its value set and to twelve significant digits, as AutoCAD solved Height
        /// 612.3456789012345 at 612.345678901, the variable of the dimensional constraint it drives given it, the variables of
        /// expressions of it worked out (numbers, names, + - * / ^, brackets and the functions sin, cos, tan, asin, acos,
        /// atan, sqrt, abs and round, angles in degrees), and the lines, arcs, circles, polyline edges and construction lines
        /// the constraints hold moved from the block's own by Newton's method, each step the least that meets the constraints,
        /// before any action works on them. Geometry the constraints leave free keeps the base point of each constraint
        /// parameter set where it is along its distance, as AutoCAD kept the left side of its Door Elevation, fixed nowhere, at
        /// a new Width; what is still free is held where the block has it, the radii and the arcs' ends before the rest where
        /// all at once cannot be met, as AutoCAD kept the fillets of its Hex Head Bolt whole at a new HdCr. Of AutoCAD's
        /// Fluorescent, Door Elevation, Window, Channel, Concrete Pipe, Hex Head Bolt, WF Beam and I Beam samples, metric and
        /// imperial, 77 of the 79 values the library set came out within 3E-12 of AutoCAD's, one of an I Beam whose own
        /// geometry is 7E-6 off its constraints 1.5E-6 off, and one of Fluorescent at Width 800 apart, AutoCAD having taken
        /// its table's row back: Width 1 200 of Fluorescent's rectangle 1 000 by 500, its corner fixed, moves its right side to
        /// x = 1 200. A table whose properties must match a row leaves a constraint parameter
        /// at the value set and the others at theirs, no row matched, as AutoCAD set Fluorescent's Width; a row that would
        /// change a constraint parameter is refused, as AutoCAD left the constraints as they were at a row of its Hex Head
        /// Bolt. A constraint parameter of no column of the table leaves its user parameters as they are, as AutoCAD kept Hex
        /// Head Bolt's Size 1 at Length 80. A flip carrying a constraint parameter mirrors its points too, as AutoCAD's Window
        /// sample's flip carries DoorWidth. The anonymous block is given a copy of the block's associative network at the
        /// values set, as AutoCAD gives its own, the dimensions of the constraints moved to the geometry and showing their
        /// values: AutoCAD 2021 set such an INSERT again from it as from its own, 15 values of 7 samples within 1E-12 of its
        /// own sets, where it set none again whose anonymous block held no copy, or one naming entities gone (eKeyNotFound).
        /// </para>
        /// <para>
        /// The INSERT is made to place an anonymous block of AutoCAD's (<c>*U1</c> and on, flagged anonymous) holding a copy of
        /// each entity of the dynamic block: moved, stretched, scaled, turned or mirrored by the actions, a governed entity
        /// shown or hidden by the state; the block's extended data AcDbBlockRepBTag names the dynamic block, and each copy keeps its
        /// source's tag with its own handle. The anonymous block the INSERT places already is filled anew where no other
        /// INSERT places it, else a new one is made, as AutoCAD 2021 made <c>*U2</c> for a second INSERT whose value it set (plugin
        /// v17). The INSERT's extension dictionary is given
        /// AcDbBlockRepresentation, with the representation data naming the dynamic block and, in AppDataCache, the record of
        /// each parameter and action AutoCAD reads the values from (ACAD_ENHANCEDBLOCKDATA); a history of grip edits it kept
        /// (ACAD_ENHANCEDBLOCKHISTORY) is kept, the node's id, the property's name and its value read back added after it, as
        /// AutoCAD 2021 added Block Table1 2, Spaces 5 Spaces and Width 5400 to its Parking sample's (plugin D26), the same
        /// property set twice in a row keeping the last value alone, as AutoCAD 2021 kept Width 120 of Width 140 and then 120
        /// (plugin GhDy3a); an INSERT of no history is given none, as AutoCAD gave none to the library's INSERTs it set, unless
        /// its block has a polar parameter or an array or a scale action: AutoCAD 2021 started the history at the first value set of
        /// a pointer, a panel with an array and a bar scaled (plugin GhDb4a); a distance is kept in the block's own units (Width 150 of
        /// Width 300 at the scale 2). The INSERT
        /// keeps its place, scale, attributes and look; the dynamic block is not changed.
        /// </para>
        /// <para>
        /// The Origin of a linear, an XY or a polar parameter is set to a point in the coordinates of the file, as AutoCAD 2021
        /// sets it (plugin GhDb4a): the point is taken into the block's coordinates (the Origin of an INSERT at (1 000, 500),
        /// not turned or scaled, set to (1 030, 520, 0) reads (30, 20, 0), and on one at a quarter turn and the scale 2 reads
        /// (10, -15, 0)), and the parameter's base point and end point move together to it, the distances kept: a panel 100
        /// wide from (0, 100) whose Origin is set to (30, 120) runs from (30, 120) to (130, 120), and the edges the stretches of
        /// its base point and its end point hold move by (30, 20), the base point's off the line too; the lines of a pointer's
        /// polar stretch stay, as it measures the end point from the base point. The set is a record of the INSERT's history in
        /// a block that keeps one (the node, Origin and the point), replacing an earlier record of the same Origin. The Origin of
        /// a rotation or a constraint parameter is read only.
        /// </para>
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the value set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the value set is not a finite number for a distance, a position or an
        /// angle, not a point for an Origin, not a whole number for a flip state or a block properties table, not the name of a state of a visibility
        /// parameter, not the label of a row of a lookup's table, or not a string for a user parameter of text.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a linear distance is below nought, a linear distance a scale
        /// action follows or a polar distance, taken to the value set, is not above the point tolerance of
        /// <see cref="Tolerance.Default"/>, a radius or a diameter is not above it, a flip state is neither 0 nor 1, or a row is not one of the block
        /// properties table's, as AutoCAD 2021 refused -1 and the row after the last (eInvalidInput).</exception>
        /// <exception cref="InvalidOperationException">Thrown when the property is read only, or its INSERT is erased, in no
        /// drawing, or scaled unlike along its axes, which AutoCAD does not take as a dynamic block's.</exception>
        /// <exception cref="NotSupportedException">Thrown when a linear parameter at nought with what its actions work on flipped
        /// is set above it, as AutoCAD 2021 grew it the other way; when the block holds a parameter or an action of a kind the library does
        /// not work out (an aligned constraint parameter), constraints it does not solve (a constraint of a kind other than a
        /// coincidence, a point on a curve, parallel, perpendicular, horizontal, colinear, tangent, a middle, a centre, fixed,
        /// equal lengths or radii, a distance along x or y, an angle of two lines or of three points and a radius; geometry
        /// other than lines, arcs, circles and construction lines flat in the block, or an expression of another function),
        /// constraints that cannot be met at the value set, a block properties table's row that would change a constraint parameter, or an action it does not work out: a stretch of an entity other than those above or of a tilted arc by one end, a stretch, a scale, a rotate, a
        /// flip or an array holding other parameters, a move holding grips of a parameter it does not carry, a move carrying a
        /// parameter other than a linear one, or one that chains its actions or that a scale or an array follows, attribute
        /// definitions of one tag moved apart where the INSERT has an ATTRIB of that tag, an attribute definition worked on by
        /// an action other than a move, a scale or a rotate about another point than its parameter's base point, a polar
        /// stretch tied to its parameter's base point, of a distance multiplier other than 1 or an angle offset other than
        /// nought, or holding an arc by one end, an entity both flipped and moved by other actions, an entity both turned or
        /// scaled and stretched or moved, as AutoCAD 2021 worked such an entity out from the INSERT's last state (plugin v21),
        /// an entity both copied by an array or turned by a polar stretch and worked on by another action, a lookup table of
        /// columns other than a linear or a polar parameter's distance, a point parameter's x and y, an XY parameter's
        /// distances, a polar or a rotation parameter's angle and lookups, a block properties table of columns other than those or of
        /// user parameters, the visibility state and attribute definitions, a lookup or a user parameter of a block whose table
        /// its properties must match (290 of 1), or a parameter of such a table of a column of a user parameter or of the
        /// visibility state, a user parameter of another kind than a text or a real, or of an expression; or when the INSERT keeps
        /// the base point of a rotation or a flip parameter away from the block's own, or that of a linear, an XY or a polar
        /// parameter a move carries or a scale or a rotate follows, beyond the point tolerance
        /// of <see cref="Tolerance.Default"/>. A base point a grip moved on a linear, an XY or a polar parameter is worked out from
        /// where the INSERT keeps it, as AutoCAD does (<see cref="MoveBasePoint"/>), and a grip edit of a polar parameter from the
        /// history of the INSERT's edits where the distance or the angle was set. Nothing is written then.</exception>
        public object Value
        {
            get => _value;
            set
            {
                if (ReadOnly && !_settable)
                {
                    throw new InvalidOperationException(
                        "The property " + PropertyName + " is read only, as AutoCAD keeps it."
                    );
                }

                if (_insert == null)
                {
                    throw new NotSupportedException(
                        "The property "
                            + PropertyName
                            + " is of a parameter the library does not work out: it sets those of linear, XY, polar, point, rotation, flip, visibility, lookup, user and horizontal, vertical, aligned and radial constraint parameters and of block properties tables."
                    );
                }

                if (PropertyTypeCode == OriginTypeCode)
                {
                    _value = DxfDynamicBlockRepresentation.MoveOrigin(_insert, _node, _part, value);
                    return;
                }

                _value = DxfDynamicBlockRepresentation.Set(_insert, _node, _part, value);
            }
        }

        /// <summary>
        /// Moves the base point of the linear, XY or polar parameter this property is a distance of, as a grip of AutoCAD's moves
        /// it: the end point stays, the INSERT keeps the base point where it was moved to, and the block is worked out from
        /// there, as with <see cref="Value"/>. A plate 100 by 50 of an XY parameter from (0, 0) to (100, 50), its right and top
        /// edges stretched by the end point, whose base point is moved by (20, 0) reads Width 80 and keeps its right edge at x
        /// 100, as AutoCAD 2021 read the plate whose corner of base x and end y was dragged by (20, 10), the top edge going up
        /// by 10 with the end point's y (plugin GhDy2a); a stretch or a move tied to the base point (BaseXDelta, BaseYDelta) moves
        /// its points by the move, and an array starts where the base point is, as AutoCAD drew the array of its XY sample's
        /// INSERT whose base point a grip took from (0, 5) to (0, 104.30). Moves add up: moving by (20, 0) and then by (5, 0)
        /// keeps the base point 25 along x. The distances the move leaves are taken to the parameter's value set and the base
        /// point stands where they put it, the end point staying, as AutoCAD 2021 read Width 70 and the base point 30 where a
        /// panel of Width 50 to 300 by 10 had its base grip dragged by 33, and Width 50 and 50 by 60 (plugin GhDy3a); an axis
        /// of an XY parameter the move leaves alone is not taken. The base point of a polar parameter is moved anywhere: a
        /// pointer from (0, 0) to (100, 0) whose base point is moved by (30, 10) reads Length 81.39 and Angle 354.3 degrees,
        /// its lines stay (the end point stays), and the INSERT's history gets the record GRIPLOC of the parameter's base grip,
        /// (30, 10, 0), as AutoCAD 2021 wrote it; a polar stretch worked out after it turns the lines about the new base point,
        /// and after an end grip dragged before it works the edits out one after the other, as AutoCAD did (the end grip to (0,
        /// 50), the base grip by 30 and the end grip to (35, 0) leave the first line from (45.43, 25.72) to (35, 0), plugin
        /// GhDb4a). The history keeps the move of the base grip of a linear or an XY parameter too, in a block that keeps one
        /// (a polar parameter, an array or a scale action), and a stretch or an array that follows the base point stays where
        /// it stands at the next value set. A move of no more than 1E-12, or one a second move brings back, leaves no record.
        /// </summary>
        /// <param name="by">The move, in the coordinates of the file (the world's, as <see cref="DxfDynamicBlockGrip.Position"/>
        /// is given): an XY parameter's along x and along y of the block, a linear parameter's along its line alone, the part
        /// across it left out, a polar parameter's anywhere in the plane.</param>
        /// <exception cref="ArgumentException">Thrown when the property is not a distance of a linear, an XY or a polar
        /// parameter.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a distance of the parameter would not be above the point
        /// tolerance of <see cref="Tolerance.Default"/> once the base point is moved and the distances taken to the value
        /// set.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the property is read only, or its INSERT is erased, in no
        /// drawing, or scaled unlike along its axes.</exception>
        /// <exception cref="NotSupportedException">Thrown when the block has a block properties table, a move carries the
        /// parameter or carries other parameters by it, a scale or a rotate follows it, the parameter is a polar one whose
        /// distance or angle was set away from the values its base point gives the block's own end point and the INSERT keeps no
        /// history of the grip edits that led there (AutoCAD 2021 worked them out one after the other), or <see cref="Value"/>
        /// would refuse the block or the INSERT. Nothing is
        /// written then.</exception>
        public void MoveBasePoint(GeoVector3 by)
        {
            if (ReadOnly && !_settable)
            {
                throw new InvalidOperationException(
                    "The property " + PropertyName + " is read only, as AutoCAD keeps it."
                );
            }

            if (_insert == null)
            {
                throw new NotSupportedException(
                    "The property "
                        + PropertyName
                        + " is of a parameter the library does not work out: it moves the base point of a linear, an XY or a polar parameter."
                );
            }

            _value = DxfDynamicBlockRepresentation.MoveBase(_insert, _node, _part, by);
        }

        /// <summary>
        /// Drags the end grip of the linear, XY, polar, rotation or point parameter this property is a distance, an angle or a
        /// position of to a point, as AutoCAD's grip does: the distance and the angle of the point from the base point, taken to
        /// their value sets, are the parameter's values, the block is worked out from them (a polar stretch turning and moving
        /// what it holds), and the INSERT's history gets the record GRIPLOC of the parameter's end grip, how far the end point
        /// went in this drag, in the block's coordinates, as AutoCAD 2021 wrote it. A pointer of two lines from (0, 0) to (100,
        /// 0), at (1 000, 500), whose end grip is dragged to (1 000, 550) reads Length 50 and Angle 90 degrees, runs its line to
        /// (0, 50) and keeps GRIPLOC (-100, 50, 0); dragged to (1 010, 500) next it keeps the one record, (-90, 0, 0), the two
        /// moves added, unless another record came between (plugin GhDy3a). The end grip of a linear parameter takes the
        /// distance along its line from the base point, that of an XY parameter each distance along its axis, each taken to its
        /// value set, and the history keeps the same GRIPLOC of the grip in a block that keeps one (plugin GhDb4a). The grip of
        /// a point parameter takes the position to the point (by (20, 10) it keeps GRIPLOC (20, 10, 0)), and the end grip of a
        /// rotation parameter takes the angle of the point about the base point from its base angle, to its value set: a bar
        /// 60 long about (0, 300) whose end grip goes from (60, 300) to (0, 360) reads a quarter turn and keeps GRIPLOC
        /// (-60, 60, 0), as AutoCAD 2021 wrote them.
        /// </summary>
        /// <param name="to">The point, in the coordinates of the file (the world's, as <see cref="DxfDynamicBlockGrip.Position"/>
        /// is given).</param>
        /// <exception cref="ArgumentException">Thrown when the property is not a distance, an angle or a position of a linear, an XY, a polar, a rotation or a point parameter, or a
        /// coordinate of the point is not a finite number.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the distance, taken to the value set, would not be above the
        /// point tolerance of <see cref="Tolerance.Default"/>, or the point of a rotation parameter's end grip is not that far from its
        /// base point.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the property is read only, or its INSERT is erased, in no
        /// drawing, or scaled unlike along its axes.</exception>
        /// <exception cref="NotSupportedException">Thrown when <see cref="Value"/> would refuse the block or the INSERT. Nothing
        /// is written then.</exception>
        public void MoveEndPoint(GeoPoint3 to)
        {
            Guard.Argument(
                Guard.IsFinite(to.X) && Guard.IsFinite(to.Y) && Guard.IsFinite(to.Z),
                nameof(to),
                "A coordinate of the point is not a finite number."
            );

            if (ReadOnly && !_settable)
            {
                throw new InvalidOperationException(
                    "The property " + PropertyName + " is read only, as AutoCAD keeps it."
                );
            }

            if (_insert == null)
            {
                throw new NotSupportedException(
                    "The property "
                        + PropertyName
                        + " is of a parameter the library does not work out: it drags the end grip of a linear, an XY or a polar parameter."
                );
            }

            _value = DxfDynamicBlockRepresentation.MoveEnd(_insert, _node, _part, to);
        }

        /// <summary>
        /// Drags a corner grip of the XY parameter this property is a distance of, other than its end corner, to a point, as
        /// AutoCAD's grip does: the corner takes the distance of one axis from the base point to the point, taken to its value
        /// set, and moves the base point along the other axis to the point, the end point staying. The corner of base x and end
        /// y (<paramref name="takesXFromEnd"/> false) takes the distance along y; the corner of end x and base y takes the one
        /// along x. The INSERT's history gets the one record GRIPLOC of the corner's grip, how far the corner went, in the
        /// block's coordinates, in a block that keeps one, and none of the distance or of the base grip, as AutoCAD 2021 wrote
        /// it: a plate 100 by 50 of an XY parameter from (0, 0) to (100, 50) whose corner of base x and end y is dragged by (10,
        /// 5) reads Width 90 and Height 55, the right edge staying at x 100, and keeps GRIPLOC (10, 5, 0).
        /// </summary>
        /// <param name="to">The point, in the coordinates of the file (the world's, as <see cref="DxfDynamicBlockGrip.Position"/>
        /// is given).</param>
        /// <param name="takesXFromEnd">True for the corner of end x and base y, false for the corner of base x and end y.</param>
        /// <exception cref="ArgumentException">Thrown when the property is not a distance of an XY parameter, or a coordinate of
        /// the point is not a finite number.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a distance of the parameter, taken to the value set, would
        /// not be above the point tolerance of <see cref="Tolerance.Default"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the property is read only, or its INSERT is erased, in no
        /// drawing, or scaled unlike along its axes.</exception>
        /// <exception cref="NotSupportedException">Thrown when <see cref="MoveBasePoint"/> would refuse the block or the INSERT.
        /// Nothing is written then.</exception>
        public void MoveCornerPoint(GeoPoint3 to, bool takesXFromEnd)
        {
            Guard.Argument(
                Guard.IsFinite(to.X) && Guard.IsFinite(to.Y) && Guard.IsFinite(to.Z),
                nameof(to),
                "A coordinate of the point is not a finite number."
            );

            if (ReadOnly && !_settable)
            {
                throw new InvalidOperationException(
                    "The property " + PropertyName + " is read only, as AutoCAD keeps it."
                );
            }

            if (_insert == null)
            {
                throw new NotSupportedException(
                    "The property "
                        + PropertyName
                        + " is of a parameter the library does not work out: it drags the corner grip of an XY parameter."
                );
            }

            _value = DxfDynamicBlockRepresentation.MoveCorner(_insert, _node, _part, to, takesXFromEnd);
        }

        /// <summary>
        /// Gets the kind of value, as AutoCAD's <c>PropertyTypeCode</c> numbers it by its <c>DwgDataType</c>: 1 for a
        /// <see cref="double"/>, 3 for a <see cref="short"/>, 5 for a <see cref="string"/>, 12 for the point of an Origin
        /// (a <see cref="GeoPoint3"/>).
        /// </summary>
        public short PropertyTypeCode { get; }

        /// <summary>Gets what the value measures, as AutoCAD's <c>UnitsType</c>: a length, an angle, or nothing.</summary>
        public DxfDynamicBlockReferencePropertyUnitsType UnitsType { get; }

        /// <summary>
        /// Gets whether AutoCAD lets the property be set, as its <c>ReadOnly</c>: true for a value looked up whose table does
        /// not allow looking back (its column's reverse lookup off); and for the distance of a horizontal, a vertical, an
        /// aligned or a radial constraint parameter a column of a block properties table holds whose properties must match a
        /// row, as AutoCAD 2021 read Width and Height of its Fluorescent sample (plugin D27b), whose value is set all the same,
        /// as AutoCAD set Width 1 200 there. It is true too for a parameter's or the visibility state's column of such a table
        /// that holds one value twice, which can also still be set: of the rows 100 x 50, 200 x 80 and 200 x 50, Width and
        /// Height are both read only (check df4). And it is true for the properties of a linear, an XY, a polar, a point, a
        /// rotation or a flip parameter no action follows, not even a lookup's: AutoCAD 2021's Properties palette refuses them,
        /// and its .NET setter sets them, which moves nothing in the block. The Origin of a linear, an XY or a polar parameter
        /// with no grip at its base point reads read only as well and is set all the same (check df4b).
        /// </summary>
        public bool ReadOnly { get; private set; }

        /// <summary>Gets the description the parameter gives the property, as AutoCAD's <c>Description</c>; empty where it gives none.</summary>
        public string Description { get; }

        /// <summary>
        /// Gets the values the property may take, as AutoCAD's <c>GetAllowedValues</c>: the list of a parameter's value set,
        /// lengths scaled as <see cref="Value"/> is, with the block's own value where the list was written without it, after
        /// the last value below it, as AutoCAD 2021 gave Door Size of its Door sample, own 750, the values 600, 700, 750, 800,
        /// 900 and 1 000 (plugin D26b); every visibility state by name; 0 and 1 for a flip; the values a lookup table gives,
        /// and its label of no match last for a lookup that is read only, Custom of AutoCAD's Roller Bearing. Empty where the
        /// parameter keeps no list, as for a value set of an increment or of none.
        /// </summary>
        /// <returns>A new array on each call, its values of the type of <see cref="Value"/>.</returns>
        public object[] GetAllowedValues() => (object[])_allowed.Clone();

        /// <summary>
        /// Gets the names a flip parameter gives its two states, for its values 0 and 1, as AutoCAD's Properties palette shows
        /// them: Not flipped and Flipped as the Block Editor names them, Left and Right for Hinge of AutoCAD's Door sample.
        /// Empty for a property of another kind, whose values name themselves.
        /// </summary>
        public IReadOnlyList<string> StateNames { get; internal set; } = new string[0];

        /// <summary>
        /// Gets whether AutoCAD's Properties palette lists the property, as AutoCAD's <c>Show</c>: its parameter's Show
        /// properties of the Block Editor, false for Stud Height and Stud Width of AutoCAD's Stud sample, whose values its
        /// lookups set; true for a property of no such setting.
        /// </summary>
        public bool Show { get; internal set; } = true;

        /// <summary>
        /// Gets whether the property's parameter is shown in the visibility state the INSERT shows, as AutoCAD's
        /// <c>VisibleInCurrentVisibilityState</c>: true for a block of no visibility parameter and for that parameter's own
        /// property; else whether the state lists the parameter, as AutoCAD 2021 read Angle of its Toilet sample in the state
        /// Elongated (Front) as not visible, and showed no grip of it. AutoCAD's Properties palette lists a property only
        /// where it is visible so and <see cref="Show"/> is true. The library's own blocks of a visibility parameter list no other
        /// parameter in any state, and AutoCAD reads every other property of them as not visible (plugin GhDyn1).
        /// </summary>
        public bool VisibleInCurrentVisibilityState { get; internal set; } = true;

        /// <summary>The id of the node of the parameter whose value is set; null for a property that is read only.</summary>
        internal string Node => _node;

        /// <summary>Which of its parameter's values the property is: 0, or 1 for the y of a point or an XY parameter.</summary>
        internal int Part => _part;

        /// <summary>Ties the property to its INSERT, its parameter's node and which of the parameter's values it is, so that its value may be set.</summary>
        internal void Bind(DxfBlockReference insert, string node, int part)
        {
            _insert = insert;
            _node = node;
            _part = part;
        }

        /// <summary>Of a user parameter of a number, what the INSERT keeps is multiplied by for <see cref="Value"/>; 0 of others.</summary>
        internal double UserFactor { get; set; }

        /// <summary>Reads the property as read only and refuses a value: it is worked out from an expression.</summary>
        internal void HeldByExpression() => ReadOnly = true;

        /// <summary>
        /// Reads the property as read only while its value is still set: a table whose properties must match holds it, as
        /// AutoCAD 2021 read and set Width of its Fluorescent sample (plugin D27b), or no action follows its parameter (check
        /// df4b).
        /// </summary>
        internal void ReadsReadOnly()
        {
            ReadOnly = true;
            _settable = true;
        }

        /// <summary>Gives the property as a line for debugging: its name and its value.</summary>
        /// <returns>The line, such as <c>Width = 1000</c>.</returns>
        public override string ToString() =>
            PropertyName + " = " + Convert.ToString(Value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
