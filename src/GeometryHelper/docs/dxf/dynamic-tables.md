# Dynamic blocks: lookups, tables and constraints

The parameters that set several properties at once: a lookup sets its inputs by a row's label, a block properties table
sets parameters and attributes by a row, and a constraint parameter is set by solving the block's constraints. The
examples are added to the drawing of the first example of
[Dynamic blocks](dynamic-blocks.md#making-one-a-linear-parameter-and-its-stretch).

## Lookup parameters

A lookup parameter's table has input columns, each the distance of a linear parameter or the x or the y of a point
parameter (`DxfBlockLookupInput.Distance`, `X`, `Y`), and rows of a label and a value for each column
([`DxfBlockLookupRow`](xref:GeometryHelper.Dxf.DxfBlockLookupRow)), as the panel SIZED above has. AutoCAD 2021 read every INSERT of such a block as dynamic and set
Size to Small to give 100 by 50, to Large 200 by 80, and Width to 150 to read Custom, as the library sets them (check
v21b); written with the edges between the action and its parameters flagged nought, as the library wrote them before, it
read none of the INSERTs as dynamic (check v21). Its property is set by a row's label, letters of either case the same,
and sets the inputs to the row's values; set any input, it reads the label of the first row of the values then, or Custom
where no row holds them. A label reads back as the table holds it, a space after it kept: AutoCAD's lookup sample labels a
row "Size 6 ", and AutoCAD read it so after the library set the sample's INSERT to it (check v21). An INSERT of the block
itself, of no saved label, reads the first row of the block's own values, else Custom, as AutoCAD 2021 read Small for a
panel's own Width 100 and Height 50 (check v21b). The parameter and its action are written
as AutoCAD saved those of ACadSharp's lookup sample, each pair of edges between the action and a parameter naming each
other and flagged 4 as the sample flags them. Values of the table are in the block's units. A column may also give the
distance along x or along y of an XY parameter (`DxfBlockLookupInput.X(xy)`, `Y(xy)`, AutoCAD's UpdatedDistanceX and
UpdatedDistanceY, as AutoCAD's Civil sample writes the first), the distance or the angle of a polar parameter
(`Distance(polar)`, `Angle(polar)`) or the angle of a rotation parameter (`Angle(rotation)`), an angle in radians, its column
of the units 1 (96) where a distance's is of 2: AutoCAD 2021 read and set such tables as the library does (check D25b, 0 lines
apart), a plate's Size Large giving 200 by 80, and 400 by 160 on an INSERT scaled by 2, a pointer's Pick B a Length of 150 at a
quarter turn, a needle's Way North a quarter turn, Angle pi then reading West, and an Angle of 1 Custom. An angle is taken
into a turn and matched within the vector tolerance, not round the circle: a row of 2 pi sets nought and reads Custom, as
AutoCAD read it. A lookup set reads, as every other, the label of the first row of the values then: set to Twin, a row of
the values of Small above it, it reads Small, as AutoCAD 2021 read it (check D25b). A lookup that a scale, a rotate or a
move carries, tied to it by an edge of the graph as in AutoCAD's Hex Nut (mm), keeps the label last set instead: it reads
an empty text until one is set, and no other value set changes it (check df4). The library writes no such lookup.

## Block properties tables

A block properties table (`AddBlockPropertiesTable`, AutoCAD's Block Properties Table) sets several properties and
attributes at once: its columns are properties of the block's parameters, as a lookup's inputs are
(`DxfBlockPropertiesTableColumn.Distance`, `X`, `Y`, [`Angle`](xref:GeometryHelper.Angle)), or attribute definitions of the block
(`DxfBlockPropertiesTableColumn.Attribute`), and each row ([`DxfBlockPropertiesTableRow`](xref:GeometryHelper.Dxf.DxfBlockPropertiesTableRow)) gives a number to each parameter's
column, in the block's units, and a text to each attribute's. Every INSERT shows the property Block Table1, a `short`: the
index of the first row whose parameters' values it shows, -1 where none does; set to a row's index, it sets each parameter
to the row's value and the INSERT's attribute of each column's tag to its text. The attributes are not matched: an INSERT
whose MARK is another row's text still reads the row of its distances. AutoCAD 2021 read the library's tables with no
audit error through its own `BlockPropertiesTable`, and read and set them as the library does (check D26, 0 lines apart):
the plate below set to the row 1 is 200 by 80 and its MARK reads P200, and twice that on an INSERT scaled by 2; Width set
to 120 then reads -1; a row of -1, or the one after the last, it refused (eInvalidInput), as the library refuses it with
`ArgumentOutOfRangeException`. The block's `BlockPropertiesTable` reads a table back: its name, its columns' names and its
rows. AutoCAD's own tables are read too: their user parameters, a text or a real a column sets (Spaces of AutoCAD's Parking
sample, read and set as AutoCAD 2021 set it, a Width set off the rows giving Spaces its value of no match, Custom), and the
horizontal, vertical, aligned and radial constraint parameters most of them are of, whose distances are read, and set as
the next paragraph says. AutoCAD 2021 read the same row, user parameters and constraint distances as the library on every
INSERT of its thirteen sample drawings. AutoCAD 2021 left the constraints of its Hex Head Bolt as they were when a row set
DIA from 10 to 6, though it solved them at DIA 6 set alone (check D27); the library solves them at the row.

A column of a linear, XY, polar, point, rotation or flip parameter with no action of its own reads read only, as AutoCAD
2021 reads it, and is set all the same, as AutoCAD's .NET setter set it (check df4b).

## Changing and removing a table

The block's `BlockPropertiesTable` also gives the `Description` and the `Columns`, each saying what it sets
([`Kind`](xref:GeometryHelper.Dxf.DxfBlockPropertiesTableColumnKind): a distance, along x or y, an angle, the visibility
state, a user parameter, an attribute, or another property as a constraint parameter's distance), its `Name`, the
`Handle` of its parameter or attribute definition and its `UnmatchedValue`, the value where no row matches.
`SetBlockPropertiesTable` changes the name, the description, must match, the columns and the rows at once: give it what
was read, changed as wanted. A column read is kept as the drawing holds it, a constraint parameter's too; new columns are
made as for a new table, and `WithUnmatchedValue` gives one a value of no match. Given back as read, the table leaves the
drawing byte for byte as it was, but for a y or a polar angle that an older version of the library wrote at the
wrong place, which is put right; a row read keeps the number the table knows it by. The grip stays where it is, the
table is tied to the parameters of its new columns, and an INSERT already placed reads its row of the new table from the
values it shows. `RemoveBlockPropertiesTable` takes the table and its grip away and leaves the parameters.

```csharp
DxfBlockTableRecord plate = db.BlockTable["PLATE"];
DxfBlockPropertiesTable table = plate.BlockPropertiesTable;
var rows = table.Rows.ToList();
rows.Add(new DxfBlockPropertiesTableRow(300.0, 90.0, "P300"));   // Width, Height and MARK
plate.SetBlockPropertiesTable(table.Name, table.Description, table.MustMatch, table.Columns, rows);
```

`AuditBlockPropertiesTable` lists the faults of columns, rows and must match as AutoCAD 2021's Audit button names them,
each with its row and column, without changing anything:

| Fault | What it is |
|---|---|
| `InvalidCell` | an empty cell of a parameter or of the visibility state, a text for a number or a number for a text, a polar or a constraint parameter's distance of 0, a row of more or fewer values than there are columns |
| `NotInValueSet` | a number outside its parameter's value set, a distance below 0, an angle below 0 or above a full turn, the name of no visibility state |
| `DuplicateRow` | a row the same as one before it: numbers 9.9E-8 apart are the same, 1E-7 apart are not, and angles of 0 and of a full turn are two |
| `InvalidUnmatchedValue` | a value of no match of another kind than its column, or one its parameter cannot take, as `NotInValueSet` says of a cell |
| `NoMatchingRow` | for a table the block must match, no row holding the block's own values |

A linear and an XY parameter's distance may be 0, as AutoCAD takes it; a polar parameter's may not, as AutoCAD passed one
and did not apply it. The x and y of a point parameter may be of any sign, and an empty cell of a user parameter or of an
attribute is no fault. Made to match, the thirteen tables of AutoCAD's sample drawings faulted in both alike: two
fluorescent fittings' passed, and the other eleven, whose blocks stand at no row, did not. `SetBlockPropertiesTable`
refuses a table with a fault, the message naming the row, and `AddBlockPropertiesTable` the faults of its columns and
rows. A column read from another drawing is refused. User parameters are read, and their columns kept and changed; the
library makes new ones with `AddUserParameter`.

Where a property of a column is set to what no row holds, the columns of the other parameters take their values of no
match, as AutoCAD takes them: with 130 the value of Width, a DX set off the rows gives Width 130, and so does a user
parameter of a column. A property of no column
leaves them, and so does a table the block must match.

A visibility state renamed is renamed in the table's rows, and one that rows or the value of no match name is not deleted. An attribute definition
erased leaves its column, and the rows are worked out by the other columns.

## Constraint parameters

A horizontal, a vertical, an aligned, a radial, a diameter or an angular constraint parameter is set by solving the block's constraints, which AutoCAD keeps in
the associative network of its BLOCK_RECORD (`ACAD_ASSOCNETWORK`), in drawings of R2010 and of R2018 alike: the distance
is taken to its value set and to twelve significant digits, as AutoCAD 2021 solved Height 612.3456789012345 of its
Fluorescent sample at 612.345678901 (check D27b), given to the variable of the dimensional constraint the parameter drives,
the variables of expressions of it worked out (numbers, the names of variables, + - * / % ^, brackets, the constants pi
and e, and the functions of AutoCAD's help but random: sin, cos, tan, asin, acos and atan in degrees, as AutoCAD read
`width*cos(60)` as half the width; sinh, cosh, tanh, asinh, acosh, atanh, sqrt, exp, exp10, ln, log, d2r, r2d, abs, sign,
round, trunc, floor and ceil; and min, max and pow of two values apart by a semicolon or a comma, as AutoCAD 2021 worked
them out through its own variables, check D34: round takes a half up, round(-2.5) to -2 and round(2.5) to 3; a remainder
`7%3` is of whole values only, 1, and of the sign of the first, `-7%3` -1; `^` is left-associative (`2^3^2` is 64) and binds looser than a leading sign (`-2^2` is 4, `0-2^2` is -4, `2^-3` is 0.125, and consecutive signs such as `--2` are refused); max(2.5;3) is the whole 3 and max(2.0;2) the
real 2; a variable named pi reads as pi; and what AutoCAD would not work out, as ln(-1), 1/0, 7.5%2, round(3000000000.5)
or random, which it draws anew each time, is refused), and
the lines, arcs, circles, polyline edges and construction lines the constraints hold moved from the block's own by Newton's
method, each step the least that meets them, before any action works on what they give. The constraints read are those of
AutoCAD's samples: coincident points, a point on a curve, parallel, perpendicular, horizontal and vertical (of a line or between two points, to a datum line), colinear,
tangent, a middle of a line or an arc, a centre, concentric, fixed (a point, or a line, an arc or a circle as a whole), equal lengths and radii, a distance along x or y or straight (of an aligned
parameter, which keeps its base point and, where nothing else gives one, its direction), an angle of two lines or of three
points and a radius. Geometry the constraints leave free keeps the base point of each parameter set where it is along its
distance, as AutoCAD kept the left side of its Door Elevation, fixed nowhere, at a new Width where the least change moves
both sides by half; what is still free is held where the block has it, the radii and the ends of arcs before the rest
where all at once cannot be met, as AutoCAD kept the fillets of its Hex Head Bolt whole at a new HdCr where the least
change shrinks them to nothing. AutoCAD 2021 solved its samples so once `AssocManager.EvaluateTopLevelNetwork` ran, and of
the 79 values the library set on its Fluorescent, Door Elevation, Window, Channel, Concrete Pipe, Hex Head Bolt, WF Beam
and I Beam samples, metric and imperial, 78 came out within 3E-12 of AutoCAD's and one, of an I Beam whose own geometry is
7E-6 off its constraints, 1.5E-6 off (check D27b). A table whose properties must match a row takes a constraint parameter as it takes any other (see
Rows, states and matching below), as AutoCAD set Height 300 and then Width 800 of its Fluorescent sample, whose own row is
1000 x 500, to 800 x 500; a constraint parameter of no column leaves the
table's user parameters as they are, as AutoCAD kept the bolt's Size 1 at Length 80; a flip carrying a constraint
parameter, as the Window sample's carries DoorWidth, mirrors its points with the rest. Setting one takes from 5 to 100
milliseconds on AutoCAD's samples, 81 for DIA of the imperial bolt, whose 130 unknowns took 800 before check D34. The
INSERT's anonymous block is given a copy of the block's network at the values set, as AutoCAD writes its own: each object
copied with a handle of its own, the copies of the entities named, the variables, the geometry and the dimensions of the
constraints at the values set, and the copy listed by the drawing's network. AutoCAD 2021 read every INSERT the library
set as the library drew it, with no audit error of its own, and set it again from the copy as from its own, 15 values of 7
samples within 1E-12 of AutoCAD's own sets one after the other (check D27b); before, it set none again until the block
was reset (`RESETBLOCK`). A block of a network and no constraint parameter is copied so too: AutoCAD 2021 set the library's
Parking sample, set to a Width, a Length, a row or a number of Spaces, again to another Width or Length just as it set its
own one after the other, in R2010 and R2018 alike, 10 sets 0 apart (check D34).

Each value is worked from where the values before it left the INSERT, which the network of its anonymous block tells. Where
one value changes several distances at once, and their base points cannot all stay, the first keeps its own and each
next one what is left: those of a row or a label in the order of the columns, then those worked out by expressions, the
leftmost base point first and of two as far left the lowest. A box whose Width is measured from its left side and Height
from its top, both read from a user parameter G or set by a row of Width and Height, so goes from 100 x 50 to 200 x 100 with
its lower left corner kept; of 48 boxes measured from either side, drawn, constrained and named in any order, the library
drew each as AutoCAD 2021 did. AutoCAD's metric Hex Head Bolt, and its metric I Beam at the row 0, show the values of a row
set on a new INSERT at once but its geometry only when the next property is set; the library draws it at once.

## Making constraint parameters

`AddHorizontalConstraintParameter`, `AddVerticalConstraintParameter` and `AddAlignedConstraintParameter` of a
[`DxfBlockTableRecord`](xref:GeometryHelper.Dxf.DxfBlockTableRecord) write a constraint parameter as AutoCAD's
BCPARAMETER does, between two points of the block's lines, arcs, circles and polyline segments, straight or arcs
([`DxfConstraintReference`](xref:GeometryHelper.Dxf.DxfConstraintReference)), with no grip, one or two, and a value set
or none. `AddGeometricConstraint` puts the constraints that keep the rest of the shape, and is written only where the
block's geometry meets it within the point tolerance. Geometry that stands off it by less is moved onto it, the least that
meets all the constraints: AutoCAD 2021 takes a constraint of any kind out of the drawing as it reads it where the geometry
stands 1E-9 off, a tangent circle or a coincident end as well as a level line.

Constrain the shape whole. A Width alone on a rectangle whose sides are not made level and upright does not say what
becomes of the other corners: AutoCAD 2021 then moved either side of the shape, by no rule found, at 348 values of random outlines
constrained in part, so the library refuses the value and names the line nothing holds. In 600 values of outlines
constrained whole it gave AutoCAD's own geometry to 1E-6 in 577, and refused the rest: values AutoCAD did not meet itself.

What hangs on a point or a line that moves is carried whole where it is taken across the constraint between them: a circle
at (120, 40), its centre level with the end of a line from (0, 0) to (30, 40), goes to (150, 80) with the end at (60, 80),
not to (120, 80), as AutoCAD 2021 drew it, and so do a line the end lies on, a line collinear with one that moves and a
circle tangent to it. Where a distance alone ties the circle, or the end moves along the level, AutoCAD carried it in some
blocks and left it in others, and the library refuses the value unless the moving point is the end of a line that is
stretched along the level, where AutoCAD left it each time. What goes along the way for itself is not carried: a side of
AutoCAD's Hex Head Bolt grows at both ends past the points held on it, and the two halves of a flange of its WF Beam,
held in one line, each go with their side of a thicker web, their fillets keeping their radius. Nor is anything carried
along where distances measured more than one way change at once, as those an expression ties do. Refused are a line that
starts on a side growing at both its ends where no distance says where that side stands, and a side of a fillet that
nothing holds level or upright: AutoCAD moved the first with the side's end and gave the fillet of the second another radius.
Blocks constrained in part may still come out otherwise than AutoCAD draws them: of 1,287 values set on random blocks with
levels between points, fixed objects and polyline arcs, 494 came out as AutoCAD's, 748 were refused and 45 were drawn
otherwise, and of 3,122 on random sketches with distances tied by expressions 1,489, 1,577 and 56. Constrain the shape
whole.

A block may stand far from its base point, as features of 0.05 at (18 867, 35 248): where its middle is more than twice its
own size off along x or y, the library solves it about that middle. On fillets, slots and loops of lines at
(35 000, 17 500), 104 of 144 values came out as AutoCAD's and 4 otherwise, where 80 did and 21 did not before.

```csharp
{
    var db = new DxfDatabase("AC1032");
    var block = new DxfBlockTableRecord { Name = "Plate" };
    db.BlockTable.Add(block);
    var outline = new DxfPolyline { Closed = true };
    outline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
    outline.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
    outline.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
    outline.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
    block.AppendEntity(outline);
    block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Segment(outline, 0));
    block.AddGeometricConstraint(DxfGeometricConstraintType.Vertical, DxfConstraintReference.Segment(outline, 1));
    block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Segment(outline, 2));
    block.AddGeometricConstraint(DxfGeometricConstraintType.Vertical, DxfConstraintReference.Segment(outline, 3));
    block.AddHorizontalConstraintParameter("Width", "", DxfConstraintReference.Vertex(outline, 0), DxfConstraintReference.Vertex(outline, 1), -20);
    block.AddVerticalConstraintParameter("Height", "", DxfConstraintReference.Vertex(outline, 1), DxfConstraintReference.Vertex(outline, 2), -20);
}
```

Width 150 and Height 80 set on an INSERT of it give the rectangle 150 by 80, in AutoCAD 2021 and in the library alike, in
DXF and DWG of R2010, R2013 and R2018.

Horizontal and Vertical take one line or two points (`EndOf(left)` and `EndOf(right)`), as AutoCAD's 2Points does. Fix
takes a point, or a line, an arc, a circle or a polyline segment as a whole. A line fixed as a whole stays on its straight
line while its ends may slide along it, and an arc or a circle keeps its centre and radius while an arc's ends may slide
round it: a fixed line from (0, 0) to (100, 0) takes a length of 120, and a fixed quarter arc of radius 50 a chord of 80,
its end then at (-14, 48), as AutoCAD 2021 drew both. `MiddleOf` takes a line, an arc or a segment of a polyline, and
`CentreOf` an arc, a circle or an arc segment of a polyline: on a rectangle 100 by 50 whose right side is a half circle
tangent to its top and bottom, a horizontal parameter from its first vertex to `CentreOf(outline, 1)` set from 100 to 150
moves the round end to x = 150, as AutoCAD 2021 moved it. With no Tangent the arc is free to slide and to change its
radius, and AutoCAD 2021 drew it from (100, 0) to (150, 80.9) with a bulge of 1.79. The library draws no such shape: a
value that moves an arc the constraints leave free so, of a polyline or an arc by itself, is refused with a
`NotSupportedException` that names the arc, and nothing is written. A Tangent at each of its ends, and a radius on it
where both have one, holds it. Of 2 500 values set on random outlines with an arc the library drew every one it did not
refuse as AutoCAD 2021 drew it, and refused some 40 it would have drawn so.

`AddRadialConstraintParameter` and `AddDiametricConstraintParameter` are put on an arc or a circle itself
(`DxfConstraintReference.Object`, or `Segment` of an arc of a polyline), `AddAngularConstraintParameter` on three points: the vertex, the point the angle is
measured from and the point it is measured to, anticlockwise. On lines from (0, 0) to (100, 0) and to (70, 70), their
starts Coincident, the angle set to pi / 2 turns the second line to (0, 98.99), its length kept; a diameter of 60 set on
a circle of radius 20 draws it with radius 30 about its centre. AutoCAD 2021 drew each as the library does, with no
audit error, in DXF and in DWG of R2010, R2013 and R2018. An angle is from 0 up to a turn: -1 is taken as 5.283185, as
AutoCAD takes it.

A new angle keeps the arm of its base point and turns the other, as AutoCAD 2021 does. It turns the base point's arm
instead where another parameter has its base point at the end point, or where a distance parameter of the block, on
whatever line, is at other than the block's own value; radii, diameters and other angles do not count. Where a distance measured
from the vertex is at other than its own value, or other parameters hold both ends, AutoCAD turned either arm by no rule
found, and the library refuses the value, as it does one the constraints meet in two ways. Of 1,037 values set on random
blocks constrained in part, 445 came out as AutoCAD's and 592 were refused: make a line Horizontal, Vertical or Fixed,
and its arm is the one that stands.

Refused, nothing written: a name taken or not a variable's name, a point or line
of another block or off the block's xy plane, a distance the constraints fix already (AutoCAD calls it over-constraining),
a geometric constraint the geometry does not meet or holds already, or that the others hold it a hair away from, a level
between two points at one place, which AutoCAD takes out, and a symmetric one. Redundancy among geometric
constraints alone is not checked. A polyline a constraint is put on is given vertex identifiers, by which AutoCAD names
its vertices. Taken out in the block's editing, a constraint parameter takes its variable and dimensional constraint with
it and leaves the geometric constraints. An entity erased takes the constraints on it out of the solution: the other
parameters are set as before, and one that measured it is refused. The INSERTs placed before a constraint parameter is
taken out are made anew from the block as it is then, their other values kept, as AutoCAD 2021 updates them: of Width 130
and Height 70, once Height is out, Width 130 and the block's own height. A value that cannot be given again is the
block's own and is logged as a warning; an INSERT scaled unlike along its axes, no dynamic block's, stays as it is drawn.

What the library writes meets the constraints to the last digit: a line held Horizontal or Vertical is exactly level or
upright, two ends a Coincident joins are one point, and each variable is the length its geometry has. AutoCAD 2021 takes
out what stands 1E-10 off. Where AutoCAD itself is given a value it cannot meet, on an INSERT of these blocks as of its
own Hex Head Bolt sample, it takes the value, moves nothing and reports audit errors until the drawing is opened again;
the library refuses such a value.

An entity moved, or a polyline given or losing a vertex, after it was constrained is refused when a value is set, as its
constraints hold it where it was: take its parameters out, or draw it before it is constrained. So is an action (a
stretch, a move, a scale, a rotation) that takes one of two entities a constraint ties, after which AutoCAD 2021 works the
constraints out again and the library does not.

The constraints go with the block into another drawing (`Insert`, `WblockCloneObjects`, `BindXref`) and into every
release saved, DXF or DWG.

## Changing parameters, user parameters

`ConstraintParameters`, `GeometricConstraints` and `UserParameters` of a block list what it holds; a polyline's sides are
listed with the Coincident constraints that join them, as AutoCAD joins them. `References` of a constraint parameter are
what it is put on, to list and highlight: two points, the circle of a radius, the vertex and two points of an angle.
`SetConstraintParameter` changes a
parameter's name, description, value or expression, value set and grips; a new value moves the block's own geometry, and
a name changed is changed in the expressions that read it. `RemoveConstraintParameter` and `RemoveGeometricConstraint`
take them out; an expression that read the parameter is emptied and keeps the value it had, as AutoCAD 2021 leaves it.
An angular parameter's expression is in degrees, as the parameters manager's, and its value set in radians: a list, a
range, or steps, which count from the block's own angle, each angle from 0 up to a turn. AutoCAD 2021 reads them as it reads
its own: with the list 30, 45, 90 and 200 degrees on a parameter, 1 radian set on an INSERT gives 45 degrees. `Vertex` of a
[`DxfBlockConstraintParameter`](xref:GeometryHelper.Dxf.DxfBlockConstraintParameter) is the point its angle is at.

A user parameter is a variable of the parameters manager, shown on every INSERT as the property of its name:

```csharp
{
    block.AddUserParameter("Gap", DxfUserParameterType.Distance, "10", "Between the holes");
    var width = block.ConstraintParameters.Single(p => p.Name == "Width");
    block.SetConstraintParameter(width, "Width", "", "Gap*12", null, 1);
}
```

Width then reads 120 and is read only, as AutoCAD 2021 keeps a property worked out from an expression; Gap set to 20 on an
INSERT moves the side to 240. The types are AutoCAD's: a distance, an area and a volume are shown on an INSERT of scale 2
as 2, 4 and 8 times the number, an angle is kept in degrees and shown in radians, and a real and a text are shown as they
are. A change that cannot be is refused by name and nothing is written: a name taken, an expression of no variable of the
block, one the constraints cannot meet, or a removal of what a table reads. INSERTs placed before a
block is changed keep what they show until a property of theirs is set.

A block properties table takes a constraint parameter (`DxfBlockPropertiesTableColumn.Distance`) and a user parameter
(`DxfBlockPropertiesTableColumn.UserParameter`, an angle's cells in radians) as columns, and a lookup table takes a constraint
parameter (`DxfBlockLookupInput.Distance`). A row set on an INSERT solves the constraints at its values, as AutoCAD 2021
did once its network was evaluated. An angular parameter is a column of either by the same members, its cells in radians,
but one with a value set is refused. A lookup table takes no user parameter: AutoCAD 2021 showed no label for one.

## Editing a block with constraints, and converting dimensions

After an edit of the block's geometry or constraints, `SolveConstraints` solves them again and places the parameters on
what they are on. The parameters hold their values: a side stretched against a Width of 100 is put back to 100, and a
shape moved as a whole stays where it was put. A block that was not edited is written as it was, to the last digit, and one
that cannot be solved (constraints met only by a circle shrunk to nothing, say) is refused and written not at all. `SetDimensionalConstraint` changes a dimensional constraint's name,
description or expression beside them, keeping its first point where nothing else holds the geometry, as AutoCAD 2021's
`-PARAMETERS` keeps it: a distance of 100 picked from (0, 0) set to 150 moves the right side, one picked from (100, 0) the
left. An angle of two lines turns the second about where they cross: (60, 30) picked second, level first line,
and 90 stands it up at (0, 67.082). Where other constraints say which way the second line runs and not the first (level,
upright or fixed, level by two points, parallel or square to a fixed line), the first turns. An angle of 0 lays the second
line on the first, and -30 is the lines of 330, as AutoCAD 2021 takes it. Two arms level
or upright by a point of each, as a horizontal from the start of one to the end of the other, are refused where the turn
would have to move that pair. A distance from a point to a line, or between two lines, keeps what was
picked first: a point 40 above a level line picked second, set to 80, sends the line 40 down. A LINE that nothing holds and
that hangs from a corner which moves goes with it whole, as the line of (30, 30) from the corner of a rectangle does when
its width is set from 100 to 150. `RemoveDimensionalConstraint` takes a constraint out with its dimension and leaves the
geometry.

`ConvertDimensionalConstraint` makes a dimensional constraint a constraint parameter, as `BCPARAMETER`'s Convert does:
the name, the expression and the description are kept and the dimension goes. A distance between two points becomes a
horizontal, vertical or aligned parameter, a radius a radial one, a diameter a diametric one, and an angle of two lines or
of three points an angular one. A distance from a point to a line, or between two lines, becomes an aligned parameter
square to the line.

```csharp
{
    DxfBlockConstraintParameter width = block.ConvertDimensionalConstraint("d1", grips: 2);
    block.SetDimensionalConstraint("d2", "d2", "", "d1/2");
    block.SolveConstraints();
}
```

## Rows, states and matching

A row is read within 1E-7: AutoCAD 2021 read the row of 200 at 200.00000001 and none at 200.0000002 (check D26b). A column
of the visibility state (`DxfBlockPropertiesTableColumn.Visibility(block)`, the connection VisibilityState as AutoCAD's own
`AddItem` wrote it) gives each row the name of a state, which the row shows and the row is matched by; an attribute
definition's cell may be empty (null), which gives the attribute an empty text, as AutoCAD 2021 gave MARK, its audit finding
no fault; an empty cell of a parameter, which AutoCAD's audit refused, and two rows the same, which it refused too and whose
property it took away once a row was set, are refused.

A table whose properties must match a row (`MustMatch`, as AutoCAD's Block Editor sets it) takes a value set in one of
its columns as AutoCAD 2021 took it (checks D26b and df4). Where the column holds no value twice, the INSERT takes the row
of the nearest value: the other columns do not count, of two values equally near the smaller one wins, and a value beyond
the last row takes that row. A user parameter takes the row of its own value alone, not the nearest. The angle of a rotation parameter is measured round the circle, that of a polar parameter as
the plain number: of the rows 0, 1 and 5.5, -1 takes a rotation to 5.5 and a polar angle to 0.

Where the column holds a value twice, the value stands beside the values of the row that holds the block's own (the first
row where none does), and the INSERT reads that row or no row. The property of such a column is `ReadOnly`, as AutoCAD
shows it, though it can still be set. An XY, a polar or a point parameter with both its values in the table goes to the
nearest point of the rows, and a point parameter with one goes to that column's nearest value.

Of the rows 100 x 50, 200 x 80 and 150 x 60, Width 120 takes the row of 100 x 50, Width 130 that of 150 x 60, Width 125
that of 100 x 50 and Width 190 that of 200 x 80; of the rows 100 x 50, 200 x 80, 200 x 50 and 150 x 60 of a block 100 x
50, Width 200 takes 200 x 50 and Height 60 stands beside Width 100. A column of the visibility state goes by the same
rule, a state in no two rows taking its row; the attributes are left as they are. A
dimension that names no block, as those of the constraints of AutoCAD's Parking sample, is copied into the anonymous
block hidden, as AutoCAD keeps them, so that Parking as AutoCAD ships it is set.

```csharp
{
    // Block properties table: Width, Height and the attribute MARK in rows; the row 1 gives 200 by 80 and MARK P200.
    var plate = new DxfBlockTableRecord { Name = "PLATE", Origin = new GeoPoint3(0, 0, 0) };
    db.BlockTable.Add(plate);
    var plateBottom = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
    var plateRight = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
    var plateTop = new DxfLine(new GeoPoint3(100, 50, 0), new GeoPoint3(0, 50, 0));
    var plateLeft = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0));
    var mark = new DxfAttributeDefinition(new GeoPoint3(10, 10, 0), "P100", "MARK", "Mark", null) { Height = 5 };
    foreach (DxfEntity platePart in new DxfEntity[] { plateBottom, plateRight, plateTop, plateLeft, mark })
    {
        plate.AppendEntity(platePart);
    }

    DxfBlockLinearParameter plateWidth = plate.AddLinearParameter("Width", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -10, null);
    plate.AddStretchAction(plateWidth, new GeoPoint2(90, -5), new GeoPoint2(110, 55), new DxfEntity[] { plateBottom, plateRight, plateTop });
    DxfBlockLinearParameter plateHeight = plate.AddLinearParameter("Height", null, new GeoPoint3(0, 0, 0), new GeoPoint3(0, 50, 0), 10, null);
    plate.AddStretchAction(plateHeight, new GeoPoint2(-5, 40), new GeoPoint2(105, 55), new DxfEntity[] { plateRight, plateTop, plateLeft });
    plate.AddBlockPropertiesTable(new GeoPoint3(0, -20, 0),
        new[] { DxfBlockPropertiesTableColumn.Distance(plateWidth), DxfBlockPropertiesTableColumn.Distance(plateHeight), DxfBlockPropertiesTableColumn.Attribute(mark) },
        new[] { new DxfBlockPropertiesTableRow(100.0, 50.0, "P100"), new DxfBlockPropertiesTableRow(200.0, 80.0, "P200") });

    var plateInsert = new DxfBlockReference(new GeoPoint3(0, -300, 0), plate);
    db.ModelSpace.AppendEntity(plateInsert);
    plateInsert.AttributeCollection.AppendAttribute(new DxfAttributeReference(new GeoPoint3(10, 10, 0), "P100", "MARK", null) { Height = 5 });
    plateInsert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Block Table1").Value = (short)1;
    Console.WriteLine(plate.BlockPropertiesTable.Rows.Count + " rows; MARK reads "
        + plateInsert.AttributeCollection.Cast<DxfAttributeReference>().First().TextString);   // 2 rows; MARK reads P200
    db.Save("panel.dxf");
}
```

## See also

- [Dynamic blocks](dynamic-blocks.md): reading, making and setting, visibility states.
- [Parameters and actions](dynamic-actions.md).
- [What the model does not do](rules.md#what-the-model-does-not-do).
