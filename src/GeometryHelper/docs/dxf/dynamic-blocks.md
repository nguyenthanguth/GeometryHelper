# Dynamic blocks

A dynamic block is a block whose INSERTs carry properties, a width or a visibility state, that change what they draw.
The library reads those properties, sets them as AutoCAD 2021 sets them, and makes such blocks in code. The
parameters and actions besides the linear one and visibility are on [Parameters and actions](dynamic-actions.md);
lookups, block properties tables and constraints on [Lookups, tables and constraints](dynamic-tables.md).

The presenter's Block Editor makes the same blocks by hand, through the same calls: BPARAMETER, BACTION, BVSTATE, BVHIDE and BVSHOW
(see [Editing](https://github.com/nguyenthanguth/opencad2d/blob/main/docs/presenter/editing.md)); thirteen such blocks, saved as DXF and DWG, were read and set by AutoCAD 2021 with the
values and geometry these calls give, and AUDIT found no error in them (probe GhBa1).

## What can be made

A dynamic block is made in a drawing of R2010 or later (`new DxfDatabase("AC1024")`) by one
call on its [`DxfBlockTableRecord`](xref:GeometryHelper.Dxf.DxfBlockTableRecord) for each parameter and one for each action, each written as AutoCAD 2021 saved its own
sample of it, and an INSERT of it is set by
`insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name).Value`. The kinds, each written and set
as AutoCAD 2021 read and set it:

- a distance: `AddLinearParameter`, with `AddStretchAction`, `AddMoveAction`, `AddScaleAction` or
  `AddArrayAction(linear, entities, columnSpacing)`;
- a distance along x and one along y: `AddXYParameter`, with `AddStretchAction`, `AddMoveAction` or
  `AddArrayAction(xy, entities, columnSpacing, rowSpacing)`;
- a distance and an angle: `AddPolarParameter`, with `AddPolarStretchAction`, `AddStretchAction` or `AddMoveAction`;
- a position: `AddPointParameter`, with `AddMoveAction`;
- an angle: `AddRotationParameter`, with `AddRotateAction`;
- the values a distance or an angle may take: a [`DxfBlockParameterValueSet`](xref:GeometryHelper.Dxf.DxfBlockParameterValueSet) given to `AddLinearParameter`,
  `AddPolarParameter`, and the overloads of `AddXYParameter` and `AddRotationParameter` that take one;
- a mirror: `AddFlipParameter`, with `AddFlipAction`;
- the entities shown: `AddVisibilityParameter`, each state a [`DxfBlockVisibilityState`](xref:GeometryHelper.Dxf.DxfBlockVisibilityState);
- named sizes: `AddLookupParameter`, its inputs [`DxfBlockLookupInput`](xref:GeometryHelper.Dxf.DxfBlockLookupInput) (a linear or a polar distance, the x or the y of a
  point, the distances of an XY parameter, the angle of a polar or a rotation parameter) and its rows [`DxfBlockLookupRow`](xref:GeometryHelper.Dxf.DxfBlockLookupRow),
  the parameter and its action in one call;
- several properties and attributes set at once by rows: `AddBlockPropertiesTable`, its columns
  [`DxfBlockPropertiesTableColumn`](xref:GeometryHelper.Dxf.DxfBlockPropertiesTableColumn) (the properties a lookup input takes, and `Attribute(definition)`) and its rows
  [`DxfBlockPropertiesTableRow`](xref:GeometryHelper.Dxf.DxfBlockPropertiesTableRow), read back by the block's `BlockPropertiesTable`;
- a distance the block's constraints hold its geometry to: `AddHorizontalConstraintParameter`,
  `AddVerticalConstraintParameter`, `AddAlignedConstraintParameter`, `AddRadialConstraintParameter`,
  `AddDiametricConstraintParameter` and `AddAngularConstraintParameter`, with `AddGeometricConstraint` (see
  [Lookups, tables and constraints](dynamic-tables.md));
- grips for placing the block, of no property: `AddAlignmentParameter` and `AddBasePointParameter`.

## What is refused, and how it was checked

A flip stands beside any other parameter, and a block takes several: the flip holds the actions of the entities it
mirrors and their parameters, as AutoCAD's Block Editor does where they are selected with them (see [parameters and
actions](dynamic-actions.md)). Refused with `NotSupportedException` before anything is written, either given second: a flip
that mirrors a part of what another action works on where the order of the two tells (a move across the reflection line),
two flips of one entity about lines neither the same nor at a right angle, an arc a stretch holds by one end; and a
rotate or a scale of an entity a stretch or a move also holds, as AutoCAD worked such an entity out from where its last
set left it, stretching a shaft to (0, 155) where the values give (50, 105) (check v21). In each check AutoCAD 2021 read the
library's files, set the values itself, inserted the block anew and kept all through a DXF and a DWG saved and opened
again: a linear parameter and its stretch written by a script in v17 (11 files of 11) and by the library in v18 (6 of 6),
new drawings of R2000 to R2018 and visibility in v19 (13 of 13), a move, a scale, stretches of arcs, circles, texts and
INSERTs, a point, a flip alone and an XY parameter in v20, a rotation in v20b, and distance multipliers and angle offsets,
arrays along a distance and in rows and columns, lookups, a turn and a scale beside a stretch, a drawing of R2018 and
AutoCAD's own XY and lookup samples set by the library in v21b (8 of 8), a polar parameter with its polar stretch and
the value sets of a rotation, an XY and a polar parameter in D25, and the ties of value sets, a stretch and a move of a
polar parameter and lookups of an XY, a polar and a rotation parameter in D25b, and block properties tables in D26. The examples below give one block of each kind as
AutoCAD took it, to be copied as they stand: the first is a whole program, and each after it a block of statements in braces
whose names are its own and whose block names no other example uses, so that any of them, or all of them in any order, may
be pasted after the first; what is not written or not set is listed under
[What the model does not do](rules.md#what-the-model-does-not-do).

## Blocks drawn in AutoCAD's Block Editor

A block drawn in AutoCAD's Block Editor often holds more than these calls write, and an INSERT of it is set too: a stretch
or a move tied to a parameter's base grip, a move whose selection holds other linear parameters and carries them, and
attribute definitions in a stretch, a move, a scale or a rotate, whose ATTRIBs on the INSERT follow. How each is worked out,
and what is still refused, is set out after the examples.

Constraint parameters of such a block (AutoCAD's horizontal, vertical, aligned, radial, diameter and angular ones) are
set too, by solving the block's geometric and dimensional constraints, which the library reads from the block's
associative network and copies into the INSERT's anonymous block as AutoCAD does: `Property(insert, "Width").Value =
1200.0` on AutoCAD's Fluorescent sample, a rectangle 1 000 by 500 fixed at its corner, moves its right side to x = 1 200
as AutoCAD 2021 did, to 3E-13 (check D27). A shape fixed nowhere keeps the base point of the parameter: Width 1 000 of
its Door Elevation keeps the door's left side, where Width's base point is (check D27b). LINEs and polyline segments
that only their joins and Horizontal, Vertical, Parallel, Perpendicular or Collinear hold, hung on a corner that moves,
go whole with it; one held in the way it runs and moving along itself keeps its far end and is stretched, so that a
corner taken from (100, 50) to (150, 50) leaves a level line to (140, 50) running from (150, 50) to (140, 50). An angle
turns the arm that does not stand, about the vertex, the arm keeping its length. A line or a polyline's segment that runs
on from a corner along the way a distance moves its point is taken as AutoCAD 2021 took it: where the block has one
dimensional constraint, a distance, whose point that moves lies left of the one kept, or below it where neither is left,
the free end of each such line at a corner no distance is measured to goes with that point, whichever side its corner is
on; a line on from a corner that moves so goes whole, with the LINEs joined to it and the polyline segments held in the way
they run, and one on from a corner that stays is made longer or shorter. Otherwise it keeps its far end where the corner
moves and stays where the corner does. So it does far from the block's origin too for a line level or upright that is all
that hangs at its corner. AutoCAD 2021 followed no rule found for a turned line on from a corner more than 30 000 from the
origin, nor for a polyline that nothing but a turned distance constrains so far out, nor in a box with a `Fix` where the
distance's first point moves and the line is on from the left one of the two measured corners, or the lower (the `Fix` of
the point that stays aside): the value is refused there. A loop of lines on from a corner that stays, and, where the
distance is upright, a polyline drawn from the corner two segments in line and then bent, AutoCAD 2021 left as they were:
refused too. Where a level, upright or point to line
distance moves its first point and a Fix of a line holds its second, the points of hung lines on the sides that move go
with them, those on a side the distance does not measure too: of a box 100 by 60 with its right side fixed, a line hung
at (30, 0) goes to (-20, 0) as the width, measured from the left, is set to 150. On an INSERT a constraint parameter keeps
its base point, also where a hung line's own point is taken first: where that leaves the hung line with no rule, the value
is refused. What follows of which point of a distance moves is of the block itself, edited by `SetDimensionalConstraint`
as by AutoCAD's -PARAMETERS. Where the only distance, nothing fixed, between two
points level or one above the other, takes first the point of a hung line at a corner, the right or upper of the two,
that point moves with its line and the other is kept. The same where the point is taken of the side that runs across the
distance and a hung line goes on from the corner the same way, whatever else holds the block: of a box 100 by 50 with a
line hung straight down from its lower right corner, the width taken first of the right side there and set to 150 keeps
the left side. A polyline hung there does it too: from a
side LINE across the distance, whichever of the two points was picked first, with one distance and nothing fixed; and
down from a top corner, an upright distance measured from it, whichever side the point is of (where a line hung at the
other point runs on along the distance the value is refused). Polylines that each hang from one of the two points and
from nothing else go with them, the point taken first moving. A rectangle whose Height and Width were set to 0 takes new
ones, each reading 0 while it is 0. Once a distance has been 0 AutoCAD 2021 keeps it at 0, or draws the next value
towards positive x or y, where this library draws the block as it was made: of 200 rectangles set to 0 by 0 and then 40
by 30, AutoCAD placed 88 elsewhere. Those rules do not cover everything AutoCAD does with geometry the constraints
leave free, and a block edited by `SetDimensionalConstraint` can come out other than under -PARAMETERS with nothing said:
of 3,546 values set on measured blocks 11 did, most with free lines, circles or polylines hung at a measured point.
Constrain what hangs where that matters. A line the constraints leave free to
turn, to stretch or to stay is otherwise refused by name, as AutoCAD 2021 follows no rule found there. So are blocks of the kinds
AutoCAD 2021 was measured to draw otherwise than these rules and for which no rule is known: among them `Equal` on what
hangs on the geometry beside a `Fix` or a stretched side, two distances with a hung line in one with a side that moves,
the only distance of a fixed side taken by a hung line's point, a hung line that goes on from a corner along a side
the distance runs along, and a distance between corners of more than four sides with nothing level or upright. These kinds do not catch every
case: of 1,000 blocks with hung lines made at random, 9 were still drawn otherwise than by AutoCAD 2021 with nothing said.
And so
are the places where AutoCAD 2021 was measured to work otherwise than the rules above: a distance read from a hung line's end at a
corner towards a point left of it or below it; a hung line that ends inside a side, or stands in one with it, where the
side's left end, the lower one of an upright side, moves, and no distance measures that side from end to end (in one
with it, also where the end the line is at stays); a chain that runs from a side inwards and back along itself; a line
hung from the end a distance keeps where another distance takes the end it moves and nothing is fixed; of a stair, a
last riser stretched while another of its chain is free and runs against it, or a Fix holds geometry; an angle of a
triangle with a right corner set anew; and an angle beside a line that hangs from a turning arm and that nothing holds
in its direction, or whose first arm turns where the two arms stand away from the block's origin; where the block has
more than one distance, a distance beside a fixed line parallel to the measured one, standing off it, whose length would
change (a box 50 by 80 with its left side fixed, its right side set 104 high); a distance with a diagonal from the
corner it keeps to a corner it moves; where the block has more than one distance, a level line hung along the value from
a corner and going on as a segment no constraint takes; a distance that takes the middle of a free line held in its way,
whose ends no distance takes, and would move it along itself, or takes the middle of a line and an end of one as long as
it (Equal); where the block has more than one distance, a distance that takes the end of a collinear line running on
outward from the points it measures (a box 100 by 40 with a line 45 long going on below its right side, set 50 high and
then wide); a distance that takes the end of a line hung in its way, slanting to it, whose other end is fixed, or an end
of the lines that go along a side from corner to corner a second time; a distance from a line to the end of a line that
would turn that line end for end; with one distance, a slanting line collinear with another, running on from a corner of
several lines past the end that stays; and an angle between two lines that meet others but not each other, one of them
free at an end. A triangle 100 wide drawn at (-1 000, 0) with its slanted side picked first was turned by AutoCAD about
its apex, and drawn at the origin about its corner. A block of a constraint or an expression the library does not solve
is refused with `NotSupportedException`, nothing written, as the paragraph on constraint parameters after the block
properties tables below sets out.

A stretch of such a block also reaches a LEADER, an old 2D POLYLINE of straight segments, a WIPEOUT, an ELLIPSE and a
HATCH: the held vertices of the first three move, an ellipse and a hatch move whole. A move takes along the parameters,
actions and grips it lists, an array of a carried parameter and the base point parameter's stretch among them; a stretch
may take the base point of another parameter, whose distance takes up the change (B 100 reads 150 once A takes its start
50 further), or the block's base point, which the INSERT follows. Once a flip that flips an entity an array copies is set, to either state, the array is drawn at the value its parameter
has, though that was never set, as AutoCAD 2021 draws it. A flip stands beside an array of a parameter it holds
and beside a move along its reflection line. A wipeout whose corners a stretch brings onto one line is written as that line
and opens again with the next value, as AutoCAD writes it.

An entity a stretch lists and names no point of moves whole by the stretch's change. AutoCAD's Block Editor lists a HATCH so
where its boundary alone reaches into the frame: of a rectangle from x 20 to 100 stretched to 130 the HATCH fills 20 to 130,
and its pattern and its seed points stand 30 further along.

AutoCAD works a value out from where the last one left the INSERT, and where two actions give another drawing in another
order the INSERT does not tell which was first. Such a value is refused by name, nothing written: a polar parameter's angle
beside a move of an entity it turns (its distance alone is set); a move of a HATCH without the entities it follows beside
another action on either; a leader or its note taken without the other, and both by one stretch, since AutoCAD lays the
leader's end by the note anew; a stretch that takes the block's base point while a flip on mirrors either that point or the
stretch's parameter alone; and an INSERT on which a stretch took the base point of a parameter past its end point.

An associative HATCH follows its boundary, as AutoCAD 2021 makes its loops anew: where the actions or the constraints
reshape what a loop follows, though no action takes the HATCH, the loop is made anew. A SOLID hatch of a rectangle 100
by 50, a closed polyline or four LINEs, whose left edge is stretched 50 fills 150 by 50. Each loop is looked at by
itself: one moved, turned, mirrored or scaled together with all it follows stays as the actions left it, and one whose
objects stay where they are stays with them, though an action moves the HATCH. So the hole of a circle of radius 10 no
action takes stays where it is while the rectangle and the HATCH move by 30: 4 685.84 filled. The library makes anew a
loop of lines and arcs whose points are those of the LINEs, ARCs and polylines it follows, an arc of it bent as the
object's is; any other loop of a reshaped boundary (a circle moved without the HATCH, one picked inside its objects, or
one whose objects no longer meet) refuses the value by name, the drawing untouched. A HATCH the visibility state hides
is left as it is. AutoCAD may also start a loop at another of its corners, which draws the same; the library keeps its own.
A loop whose objects no action reshapes is kept as the block's definition holds it, also where the definition's loop no
longer agrees with them; AutoCAD 2021 may make such a loop anew (the HATCH of a closet of a real drawing came out 0.0014
by 0.006 of the drawing's units otherwise).

## Drawings saved before R2010

AutoCAD saves a dynamic block into a drawing of R2000, R2004 or R2007 under an anonymous name (`*U1`), its true name in
the extended data of its BLOCK_RECORD, and gives the name back on opening. `Open` and `Parse` do the same, of DXF and
DWG: the record, its BLOCK and every INSERT of it take the true name, so the block is dynamic and its INSERTs know their
block and values. A true name another block has is given a number after it (`GH_PANEL$0$`), as AutoCAD gives one; an
empty name, one starting with `*`, and a block without its evaluation graph are left as they are. `Save` to a version
before R2010 writes the anonymous name and the true name again. A block with 2D constraints or constraint parameters
([tables and constraints](dynamic-tables.md)) stays dynamic in each of these versions: a length of 100 set to 150 in
AutoCAD 2021 on a DWG of R2000 or R2004 saved here draws what it draws on AutoCAD's own R2000 file. Inserting or cloning a
dynamic block into a drawing of R2000, R2004 or R2007 keeps it dynamic, as AutoCAD 2021 does: a plate of a Width of 100
brought into a drawing of R2000 by `Insert` is saved as DXF or DWG, opens there with no audit error and is set to 270.
A drawing older than R2000, which holds no objects, takes a copy that is not dynamic.

## Reading the properties of an INSERT

A dynamic block is found as
ezdxf finds it, by the extended data `AcDbDynamicBlockGUID` of its BLOCK_RECORD, or `AcDbBlockRepBTag` of the anonymous
block that stands for it (`DynamicBlockTableRecord`, `AnonymousBlockTableRecord`); it is dynamic (`IsDynamicBlock`) where its
extension dictionary holds its evaluation graph (ACAD_ENHANCEDBLOCK), as AutoCAD 2021 read it: the Bore, PVI, Station and
Valve blocks of its samples keep the GUID over an empty extension dictionary and are not, nor are their INSERTs, and a
block whose GUID was taken out and its graph kept is (check D26b). A MINSERT is no dynamic block reference, of a dynamic
block or of the `*U` block of one: `IsDynamicBlock` is false and it has no properties, as AutoCAD 2021 gave it none. Nor
is an INSERT of a `*U` block whose extension dictionary holds no entry AcDbBlockRepresentation, as a copy made without its
dictionaries or `new DxfBlockReference(point, insert.AnonymousBlockTableRecord)`: copy an INSERT by `Clone` to keep it
dynamic. `DynamicBlockTableRecord` still names the block its tag names.
Its dynamic properties
are read, not worked out: `DynamicBlockReferencePropertyCollection` gives, as AutoCAD's does, each property's
`PropertyName`, `Value`, `PropertyTypeCode`, `UnitsType`, `ReadOnly`, `Description` and `GetAllowedValues()`, its value the one
AutoCAD saved for the INSERT (the XRECORD of the parameter's node under AcDbBlockRepresentation, AppDataCache and
ACAD_ENHANCEDBLOCKDATA of its extension dictionary), or the block's own where it saved none, as for an INSERT of the
dynamic block itself. Each parameter of the block's evaluation graph gives its own, in the order of the graph: a linear
parameter its distance, a polar one its distance and its angle, an XY one its distances along x and along y, a rotation one
its angle from its base angle, a point one its position's x and y (`Anchor X`, `Anchor Y`), a flip one 0 or 1 (a `short`), a
visibility one its state, the first of its states where none is saved, every state allowed, and a lookup one the value its
table gives, read only where the table allows no reverse lookup, and then of its label of no match allowed last, as
AutoCAD 2021 gave Custom last to Ball Count and the other read-only lookups of its Roller Bearing; a lookup of a visibility
state reads the row of the state shown, as AutoCAD read Part Number SSI-4 of its Shoulder Screw (check D26b). Lengths are scaled by the largest of the INSERT's scale
factors and angles are in radians: the door whose linear parameter Width AutoCAD stretched from 900 to 1 000, inserted at a
scale of 2, gives `Width = 2000.0`, `UnitsType` `Distance`; AutoCAD 2021 read a distance of 7.5 along x as 22.5 at the
scale (2, 3, 2), and as 15 at (2, 2, 1), where `IsDynamicBlock` is false, as it read such INSERTs. A value set's list is
allowed where its flags (96, or 97 for the second set) hold 8; AutoCAD gave none of a list under the flags 1, 2 or 4. The
block's own value is one of the list where the list was written without it, after the last value below it: Door Size of
AutoCAD's Door sample, own 750, allows 600, 700, 750, 800, 900 and 1 000, a list written 300, 200, 50 of an own 100 allows
300, 200, 50, 100, and a value set is taken to it, 760 and the tie 725 to 750, as AutoCAD 2021 took them (check D26b); a
value an INSERT shows off the list is not added.
Each linear, XY, polar, rotation and constraint parameter also gives `Origin`, as AutoCAD 2021 does after the properties of the parameter: its base point in the block's own coordinates (a `GeoPoint3`, not scaled by the INSERT), `PropertyTypeCode` 12, no units, `Show` false, so that Properties does not list it, `ReadOnly` false for a linear, XY or polar parameter with a grip at its base point and true for the others; set for the first three to a point of the file's coordinates, which moves the base point and the end point together (see [parameters and actions](dynamic-actions.md)). A plate whose base point a grip moved by (20, 10) reads `Origin` (20, 10, 0); a flip, a point, a visibility and a lookup parameter give none (probe GhDy3a). A block properties table gives the index of
the row the INSERT matches (`Block Table1`, a `short`, -1 for none), a user parameter its text or real, and a horizontal, a
vertical, an aligned, a radial or a diameter constraint parameter its distance, an angular one its angle in radians, set by solving the block's constraints, as set out
below. AutoCAD 2021 read the same names, values (to 1E-9, most to the bit),
types, units, read-only flags, descriptions and allowed values on ACadSharp's AutoCAD-saved samples.

```csharp
// Every dynamic property of every INSERT in model space of a drawing on disk.
foreach (DxfBlockReference reference in DxfDatabase.Open("panel.dxf").ModelSpace.OfType<DxfBlockReference>())
{
    foreach (DxfDynamicBlockReferenceProperty p in reference.DynamicBlockReferencePropertyCollection)
    {
        Console.WriteLine(reference.Handle + " " + p.PropertyName + " = " + p.Value + " (" + p.UnitsType + ")");
    }
}
```

## Making one: a linear parameter and its stretch

A dynamic block is made in code from a block of a drawing of R2010 or later, which `new DxfDatabase("AC1024")` makes from
nothing: `AddLinearParameter` gives it a linear parameter, a distance from a base point to an end point that every INSERT of it shows as a property of the parameter's
name, with the values it may take (`DxfBlockParameterValueSet.Increments(minimum, maximum, increment)`, `List(values)`, or
null for any), and `AddStretchAction` ties the entities to it: as the distance grows by an amount, the points of the lines
and polylines inside the stretch frame (a rectangle of two corners, in the block's coordinates) move by that amount from
the base point towards the end point, so an entity across the frame stretches and one inside it moves whole. A rectangle
100 by 50 given Width from (0, 0, 0) to (100, 0, 0), from 50 to 300 by 10, the stretch of its right edge by the frame
(90, -10)-(110, 60), and an INSERT of it whose Width is set to 200:

```csharp
using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

var db = new DxfDatabase("AC1024");                              // a new drawing of R2010, in millimetres
var panel = new DxfBlockTableRecord { Name = "PANEL", Origin = new GeoPoint3(0, 0, 0) };
db.BlockTable.Add(panel);
var right = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
var bottom = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
var top = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
var left = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0));
foreach (DxfLine line in new[] { right, bottom, top, left })
{
    panel.AppendEntity(line);
}

DxfBlockLinearParameter width = panel.AddLinearParameter("Width", "Overall width", new GeoPoint3(0, 0, 0),
    new GeoPoint3(100, 0, 0), -20, DxfBlockParameterValueSet.Increments(50, 300, 10));
panel.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), new[] { right, bottom, top });
var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), panel);
db.ModelSpace.AppendEntity(insert);
insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = 200.0;
db.Save("panel.dxf");
```

The frame holds the right edge whole and the right ends of the bottom and the top; the left edge has no point in it and is
not given (an entity given with none is refused, as are the kinds listed below that a stretch does not take). An INSERT shows
`Width = 100.0` until its property is set; AutoCAD 2021, given the same block (plugin v17), set it to 200 and moved the right edge to x = 200, took
75 to 70, 77 to 80 and 400 to 300 by the value set, and kept the values through a DXF and a DWG saved and opened again. The block is written as AutoCAD's Block
Editor saves one: the extended data AcDbDynamicBlockTrueName, AcDbDynamicBlockGUID (a new GUID) and AcDbBlockRepETag on
its BLOCK_RECORD, a tag on each of its entities, the evaluation graph and the purge preventer in its extension dictionary,
each parameter with its two grips and their location components, and the classes listed; the graph of the block above is
AutoCAD 2021's own save of it, number for number. A block may be given several parameters, each with its actions, named
Linear, Linear1 and Stretch, Stretch1 and on as AutoCAD names them; a second parameter Height from (0, 0, 0) to (0, 50, 0)
with the frame (-10, 40)-(110, 60) over the top gives each INSERT Width and then Height. Writing the parameter and the
stretch of the rectangle takes about half a millisecond, and tagging and stretching a block of 1 000 lines 15 milliseconds
under .NET Framework 4.8 and 30 under .NET 10.

## Setting a value

Setting `Value` works the block out as AutoCAD's `DynamicBlockReferenceProperty.Value` does. The value is taken to the
value set as AutoCAD 2021 took it (plugins v17 to v20): to the nearest step of an increment, a tie to the step below, so that
75 goes to 70, 85 to 80, 77 to 80 and 400 to 300 of the set above, and 95 to 90 though the block's own is 100. The steps of a
linear, XY or polar parameter are counted from the block's own distance (check G40): a value below the minimum goes to the
least step within it, one above the maximum to the greatest within it, and one up to the maximum to the nearest step, which
may pass it, 200 to 207.01 of 102.01 to 200 by 15. A step that falls a hair below the minimum in floating point is passed
over, so that of an own 132.01 the first half step of that set goes to 117.01. A distance goes to the nearest of a list, a
tie to the block's own value where it is one of the two, else to
the one written first, the lesser of a list written from the least up, whatever value the property had: of 50, 100 ...
300, 75 and 125 go to 100 and 175 to 150 for a block's own 100, and 125 to 100 and 225 to 250 for an own 250; and as given
where there is no set. AutoCAD 2021 took all 358 ties of lists of 3 to 6 values so (check D25b, 278 of linear parameters,
47 of an XY and 33 of polar ones, each approached from every value of its list, alike in two sessions), and the 20 of
checks v20 and D25 too, which the library took before by the value the property had. The INSERT is then made to place an anonymous
block, `*U1` the first the drawing has not, holding a copy of each entity of the block with the points the stretches hold
moved by the change: here the right edge at x = 200 and the right ends of the bottom and the top with it, the left edge at
x = 0. The anonymous block names the dynamic one in its extended data AcDbBlockRepBTag, each copy keeps its source's tag
with its own handle, and the INSERT's extension dictionary is given AcDbBlockRepresentation, with the representation data
naming the dynamic block and the record of each parameter and action AutoCAD reads the values from
(ACAD_ENHANCEDBLOCKDATA under AppDataCache), the end point of Width at (200, 0, 0). A history of grip edits the INSERT
keeps (ACAD_ENHANCEDBLOCKHISTORY) is kept, the value set added after it (its node's id, the property's name and the value
read back), as AutoCAD 2021 kept the history of its Parking sample's INSERT and added each value it set; an INSERT of none
is given none, as AutoCAD gave none to the library's INSERTs it set (check D26), unless its block has a polar parameter, an array or a scale action: AutoCAD 2021 started the history (a `1070` of 3) at the first value set or grip dragged of a pointer, of a panel with an array and of a bar a scale action scales, and the same property set twice in a row keeps the last value alone (probes GhDy3a and GhDb4a); a distance is kept in the block's own units, Width 150 of Width 300 on an INSERT scaled by 2. AutoCAD 2021 read
such an INSERT, written by a script, as Width 150 with its stretched lines, and set it again (plugin v17).
`DynamicBlockReferencePropertyCollection` reads 200 back; the dynamic block itself keeps 100. Set again, the INSERT's
anonymous block is filled anew where no other INSERT places it, else the INSERT is given one of its own. A length of an
INSERT scaled by 2 is twice the block's: 300 set on it moves the right edge to x = 150 in the block. A block of the
parameters and actions this section writes is worked out: a property of a block holding another parameter or action (a
constraint, a block properties table), or an action that moves other parameters in a way
refused below, or scales or turns about another point than its parameter's base point, is refused with
`NotSupportedException`; nothing is written then. An INSERT scaled unlike along its axes is no dynamic block's to
`IsDynamicBlock`, as to AutoCAD, and yet takes sets, as AutoCAD 2021 took them at the scales (2, 1, 1), (1, 3, 1) and
(2, 3, 1): a length by the largest factor, so a width of 130 set at (2, 1, 1) draws 65 in the block. A grip, an Origin
and a turn that would skew an ATTRIB are refused on one. A value is a number, a whole number taken as the distance
it is.

Nought and below are taken as AutoCAD 2021 takes them (check G40). A linear distance below nought is refused; nought is
taken where the value set lets it be, the stretched lines of no length, unless a scale action follows the parameter. A
flipped parameter standing at nought is not set again until it is flipped back, as AutoCAD grows it the other way from
there. An XY distance below nought leaves the parameter as it was; one that is nought is set again by a value below
nought alone, -30 giving 30, and left by one above. A polar distance of
nought leaves it too, and one below nought turns it by half a turn: -30 on a Reach of 90 reads 30 at the angle pi. A
radius or a diameter of nought is refused; a constraint distance below nought leaves the parameter as it was, and one of
nought is taken, as AutoCAD 2021 takes them. A value set takes a constraint distance as it takes a linear one: to the
nearest step of an increment from the block's own distance, and above the maximum to the greatest step within it.

Setting Width takes under a millisecond, and on
each of 1 000 INSERTs of a drawing under half a second, or about 4 seconds in a block held by 2D constraints; setting it
again on each takes a third of a second, 3 to 4 seconds with constraints. 4 000 INSERTs without constraints take under
3 seconds and 10 000 take 17; 2 000 with constraints take 13. An INSERT keeps the anonymous block it alone places, which is
filled anew; a definition saved anew (as AutoCAD's `UpdateAnonymousBlocks`) makes new ones and leaves the old, which
AutoCAD 2021 also keeps in a DXF, drops when it saves a DWG, and `Purge` takes out.

An INSERT read from a file can be drawn otherwise than its values say: a block whose Width reads 130 and is drawn 70.
AutoCAD 2021 does not draw it anew from the values: it lays what a change does on the block as it is drawn, so Width 80
set on it draws 20, and Height set leaves the width drawn 70. The same is done for an anonymous block read from the file
that the INSERT places alone, or with INSERTs that keep the same values, as AutoCAD's COPY leaves them: a stretched or moved point keeps how far off it stood, and a turn, a flip or a scale turns,
mirrors or scales it (an entity 1 to the right and 2 up of a block turned by 45 degrees ends 0.707 to the left and 2.121
up). Where that is not worked out the set is refused with `NotSupportedException`, naming it, and nothing is written: a
block with an array or a HATCH, one with constraints where an entity a constraint holds stands otherwise (an entity no
constraint holds stays as drawn), two actions of different kinds on an entity, a shape that is not the one the values
give, moved (words turned in the block are such a shape, as is a polyline with a vertex more), or words a flip takes that
the drawing's fonts do not measure in a block otherwise drawn off.

A block holding more or fewer entities than its definition is changed as it stands: each entity drawn is told by the tag
AutoCAD gives it (the 1071 of `AcDbBlockRepETag`), so one erased from the `*U` block stays erased, one added without a tag
stays as it is, and a second of one tag is changed as the first. Refused in a block drawn off: one with constraints, one
whose base point the set moves, one with a dimension or a HATCH added, and one whose entities keep no such tags and are
not those of the definition one for one. A definition changed in memory and not yet saved by `UpdateAnonymousBlocks` is
drawn from the values.

Every set is laid on the drawn block as the change it makes, as AutoCAD 2021 lays it: a scale by the ratio of the new value
to the old about its base point, a turn by the difference of the angles, a move or a stretch by the difference of the
places. So where an entity takes two actions that do not commute, such as a scale and a turn about different points, what
is drawn depends on the order of the sets: a circle at (52, 104) scaled and then turned by AutoCAD and by the library
alike. `UpdateAnonymousBlocks` draws from the values anew, with no history.

A copy of a dynamic INSERT (`Clone` appended, `GetTransformedCopy`, `WblockCloneObjects`, `Insert` of a drawing) keeps the
values the INSERT saved, as AutoCAD's COPY, MIRROR, WBLOCK and INSERT keep them: its properties read as the original's
and a set on it draws as AutoCAD draws it. In another drawing that has a block of the name already, a set changes the
anonymous block brought, as AutoCAD 2021 did after `WblockCloneObjects`, not one drawn anew from the block there.

No two dimensions of the drawing name one `*D` block through this: as AutoCAD 2021 writes them, a dimension of the
block's constraints (on `*ADSK_CONSTRAINTS`) is copied hidden, with no block, and any other copy has a block of its own,
one of each scale where it is annotative, filled anew when the INSERT is set again. An array's copy of a dimension is drawn
where it stands. AutoCAD refuses a DXF where a constraint's dimension shares a block
("Invalid dimension block name."); a file written so before is cured when it is saved: of High set to 70 in a block of
100 by 50, the definition's dimension keeps `*D1` and the copy names none.

## Visibility states

`AddVisibilityParameter` gives a block a visibility parameter: named states, each a `DxfBlockVisibilityState` of a name and
the entities of the block shown in it. The entities the states name are governed by it, each shown in the states that name
it and hidden in the others; an entity named in no state is shown in every state. Every INSERT shows the first state until
its property is set, and the block is kept in that state, as AutoCAD keeps it: a governed entity not named in the first
state is made invisible. A sign of a frame, a cross and a tick, added to the drawing above, with an INSERT showing the tick
(each example after the first is a block of statements of its own, its names its own, to be pasted after the first alone
or with any of the others):

```csharp
{
    var sign = new DxfBlockTableRecord { Name = "SIGN", Origin = new GeoPoint3(0, 0, 0) };
    db.BlockTable.Add(sign);
    var frame = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 0, 0));
    var cross = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 40, 0));
    var tick = new DxfLine(new GeoPoint3(10, 20, 0), new GeoPoint3(20, 10, 0));
    foreach (DxfLine signLine in new[] { frame, cross, tick })
    {
        sign.AppendEntity(signLine);
    }

    sign.AddVisibilityParameter("Mark", "What the sign shows", new GeoPoint3(20, -10, 0), new[]
    {
        new DxfBlockVisibilityState("Cross", new DxfEntity[] { cross }),
        new DxfBlockVisibilityState("Tick", new DxfEntity[] { tick }),
        new DxfBlockVisibilityState("Blank", new DxfEntity[0]),
    });
    var mark = new DxfBlockReference(new GeoPoint3(200, 0, 0), sign);
    db.ModelSpace.AppendEntity(mark);
    mark.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Mark").Value = "Tick";
    db.Save("panel.dxf");
}
```

Each INSERT of SIGN gives `Mark = Cross` until set, its allowed values Cross, Tick and Blank; the one set shows the frame and
the tick, the cross hidden in its anonymous block, and reads `Mark = Tick` back. A state is set by its name, letters of
either case the same, and one the parameter has not is refused (`ArgumentException`). The parameter is written as AutoCAD
2021 saved the visibility parameter of ACadSharp's sample: the parameter at the location with the governed entities and
each state with the entities shown in it, its grip and the grip's two location components, four nodes and three edges of
the evaluation graph, number for number. A block takes one visibility parameter, as AutoCAD's Block Editor gives it one, and
may take linear parameters besides: its INSERTs keep the state and the distances together. Every state lists the block's
other parameters, their grips and its actions, those added before the visibility parameter and those added after it, as
AutoCAD's Block Editor lists them in each state of its Door sample: a Width of SIGN is shown, with its grip, in Cross, Tick
and Blank alike. AutoCAD 2021 read a state that lists none as hiding them (Width not visible in any state, its grip not
shown), as the library wrote them up to 13.11.0 (probe GhDb1). Writing the parameter takes a fifth of a millisecond.

## Grips, reset and the states of a block

`GetDynamicGrips` gives the custom grips AutoCAD shows on a dynamic INSERT selected, where the INSERT's values put them,
in the coordinates of the file: of each linear, polar, XY, rotation and horizontal, vertical, aligned, radial, diameter or angular constraint
parameter the grip at its end, of an XY parameter the grips at its two other corners after it (base x with end y, end x
with base y), of each flip, point, visibility and lookup parameter and of a block properties table its grip, in the order
of the grips in the block's graph. Each `DxfDynamicBlockGrip` gives its `GripType`, its `Position`, the `BasePoint` its parameter measures
from, the `Direction` an arrow points (along a linear parameter, across a flip's line, to the other side while flipped)
and the `PropertyNames` it sets. A grip stands where the block puts it, moved as the point it follows moved: Width set to
200 on an INSERT of the panel above at (1 000, 500) turned a quarter turn has its grip at (1 000, 700), its base point
(1 000, 500) and its direction (0, 1). On AutoCAD 2021's Architectural and Annotation samples every custom grip
`GetGripPoints` gave came out at its point and in its order (probe GhDyn1), Door Size of the Door at (750, 0), Hinge at
(375, -312.5) and Opening Angle at (-125, 375). A rectangle 100 by 50 of an XY parameter from (0, 0) to (100, 50) inserted
at (1 000, 500) gives its grips at (1 100, 550), (1 000, 550) and (1 100, 500), and a block properties table at (0, -20)
its grip at (1 000, 480), of the type `BlockTable`, as AutoCAD 2021 gave them (probe GhDb1). A linear or an XY
parameter's base grip is given where an action follows its base point (a stretch or a move of BaseXDelta and BaseYDelta, an
array), as AutoCAD 2021 gave it (probe GhDy2a), after the end grip in the order of the block's graph: the plate above with a
stretch of its bottom left corner that follows the base point gives (1 100, 550), (1 000, 500), (1 000, 550) and (1 100, 500),
and an XY array its base grip too, and a linear parameter's on a fresh INSERT as well (its grip stood where the insertion grip is, which AutoCAD left out, and dragged it moved the base point, probe GhDy3a). A polar parameter always gives its base grip, after the end grip, the pointer of one polar parameter at (1 000, 500) giving (1 100, 500) and (1 000, 500). A
base grip's `Position` is its `BasePoint`, and dragged it moves the base point
(`DxfDynamicBlockReferenceProperty.MoveBasePoint`, see [parameters and actions](dynamic-actions.md)); without such an action
the base grip of a linear or an XY parameter is not given, as a value set moves the end alone and AutoCAD 2021 showed none of an XY parameter's. A rotation, a flip and a point parameter have none: the grip at the insertion point of a bar and of a flip moved the INSERT.

A block of a visibility parameter shows a parameter, its grip and its property in the states that list it, as AutoCAD's
Block Editor lists them: `VisibleInCurrentVisibilityState` is false for the others, and their grips are not given, as
AutoCAD 2021 showed no grip of the Angle of its Toilet sample in the state Elongated (Front). `Show` is the parameter's Show
properties, false for Stud Height of AutoCAD's Stud sample; AutoCAD's Properties palette lists a property where both are
true. `StateNames` gives the names of a flip's two states, Not flipped and Flipped, or Left and Right for Hinge of the
Door sample.

`ResetBlock` puts every value of the INSERT back to the block's own, as AutoCAD's `ResetBlock` and RESETBLOCK: the INSERT
places the dynamic block again and its AcDbBlockRepresentation goes, the extension dictionary kept, as AutoCAD 2021 left
it. The place and the scale of the INSERT stay, and so do its ATTRIBs not locked in the block and those of a mirrored
INSERT; a locked ATTRIB goes back to its definition's place, wherever a value or a hand took it. The anonymous block stays
in the drawing until purged:

```csharp
{
    DxfBlockReference reset = db.ModelSpace.OfType<DxfBlockReference>().First(i => i.DynamicBlockTableRecord.Name == "PANEL");
    reset.ResetBlock();
    // reset.Name is PANEL again; Width reads 100.
}
```

`GetVisibilityStates` lists a block's states, as the Block Editor's Visibility State box does, each a
`DxfBlockVisibilityState` of its name and the entities it shows: SIGN reads Cross (the cross), Tick (the tick) and Blank
(none), the frame in no state, shown in all three.

## Lookup tables of lists, flips and states

A lookup table's cell of a distance, an angle or a position may be a list of numbers parted by commas. A panel whose table
has the row "150,200" shows its label at Width 150 and at 200, and choosing the label sets 150. A flip is an input of 0
(not flipped) or 1, and the visibility state one of its name. A range such as [600,900] is not worked out: a table
holding one broke the properties of an INSERT in AutoCAD 2021, in every form tried. A lookup parameter with no action
(`AddLookupParameter` of a name, a description and a location) shows an empty text, read only.

A block made in AutoCAD may chain two lookup tables to one lookup property: the property's own table, such as one whose
input is the visibility state, and a second that no parameter names, whose inputs are distances. A distance set runs
the second table and the label it gives chooses the state; a state set runs the first and gives the distances back; the
lookup set does both. A property that neither table reads leaves the label as it is. A new INSERT of such a block reads
the state its sizes are the row of, not the block's first state, as AutoCAD 2021 read it, though the block itself is
drawn until a property is set. Where the values are no row, the label reads `Custom` and the state stays. The library
reads and runs such a chain; it does not make one. Two chained lookups that read one parameter are refused by name, and
so is a value that leads to a label only one of the two tables has: AutoCAD takes the value back there.

## See also

- [Parameters and actions](dynamic-actions.md): move, scale, point, rotation, flip, XY, arrays, polar parameters and value sets.
- [Lookups, tables and constraints](dynamic-tables.md).
- [Blocks and attributes](blocks.md): INSERTs and attributes.
- [What the model does not do](rules.md#what-the-model-does-not-do).
