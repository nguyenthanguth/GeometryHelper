# Entities and curves

What every entity has (its look, its box, its shapes), the curves and how they are walked, cut, converted and joined,
and each entity's shape given typed.

## What every entity has

Every entity has AutoCAD's `Layer`, `Color`, `ColorIndex`, `TrueColor`, `Linetype`, `LinetypeScale`, `LineWeight`,
`Visible` and `Transparency`, its `Handle`, `OwnerHandle`, `XData`, `Hyperlinks` and `ExtensionDictionary`, its `Owner` and
`BlockName`, its `DxfName`, the type its record is written under, and `GetGeometry()`, the library's shapes for it as [`DxfReader`](xref:GeometryHelper.Dxf.DxfReader) reads it, a LEADER its curve and a
MULTILEADER the lines of its leaders. A true colour's `Color` carries the
index nearest it, orange (0xFF8000) the index 30, and is written with it. `Transparency`, group 440, is a [`DxfTransparency`](xref:GeometryHelper.Dxf.DxfTransparency):
BYLAYER where the record gives none, BYBLOCK, or an alpha from 0, clear, to 255, solid, `new DxfTransparency(127)` the 50 per
cent of AutoCAD's dialog, written 33 554 559 (0x0200007F); a file older than R2004 has none and refuses one. Its
`Hyperlinks` are those of its extended data of PE_URL, written as AutoCAD writes them:
`line.Hyperlinks.Add(new DxfHyperLink { Name = "https://example.com/B-12.pdf", Description = "Plate B-12" })`.
`SetPropertiesFrom` takes the look of another entity, checked whole before anything is written, and `SetDatabaseDefaults`
that of a drawing's current variables: the layer, colour and linetype, in a drawing of R2000 or later the linetype scale
and lineweight, and in one of R2004 or later the transparency, so that with `database.Cetransparency` set to the alpha
178 (30 per cent) a line given the defaults is 30 per cent transparent, as AutoCAD's `setDatabaseDefaults` makes it; an
R2000 drawing has no transparency to give and leaves the entity as it was. `line.HandOverTo(circle, true, true)` puts an entity made in code in the line's place,
as AutoCAD's `HandOverTo` hands the id over: the circle is written where the line stood in its block, under its handle, owner
and reactors, so that a group that held the line holds the circle, with the line's extended data and extension dictionary
where the flags keep them, else its own and none; the line's extended data kept where it has none leaves the circle its own,
as AutoCAD 2021 keeps it. The line is in no file from then on, a copy of what it was. A copy of an annotative TEXT handed
the place writes its contexts where the line's extension dictionary is not kept, as `AppendEntity` writes them; kept, the
line's dictionary stands for the copy's, as AutoCAD writes it. Kept, a dictionary of contexts of another kind of entity is
refused before anything is written, since AutoCAD 2021 keeps such contexts unconverted and crashed reading its own drawings
of them: a TEXT of contexts handed over to an MTEXT keeping its dictionary throws `ArgumentException`, as do an MTEXT handed
to a TEXT, an INSERT to a TEXT and a TEXT to an INSERT. A TEXT, an ATTDEF and an ATTRIB take one another's contexts, which
AutoCAD read; a LINE, never annotative, takes any. Not keeping the dictionary, the new entity writes contexts of its own.

`DxfName` is the group 0 of the record, as AutoCAD's class names its `DxfName`: `LINE`, `LWPOLYLINE`, `INSERT`, `DIMENSION`,
`ACAD_TABLE`, `REGION`. It is the name in the drawing's own version, so the same 2D polyline is `LWPOLYLINE` in a drawing
of R2000 and `POLYLINE` in the R12 drawing it is saved as, and a class does not give one name: a `DxfPolyline2d`, a
`DxfPolyline3d`, a polygon mesh and a polyface mesh are all `POLYLINE`, and every dimension class is `DIMENSION`. An entity
made in code, `new DxfLine(a, b).DxfName`, gives `LINE` before it is in any drawing.

### Its box and its shapes

`GeometricExtents` is the box of its shapes, a [`GeoAabb3`](xref:GeometryHelper.Geometry.GeoAabb3); an entity with none, a REGION or a LINE of no length, throws, as
AutoCAD throws for an entity with no extents. A text has no fonts here, so its box is the point it stands at. `GetPlane()`
gives the plane it lies in, that of its extrusion through its first point where all of it lies there, else the one its shapes
span, to `Tolerance.Default`, and `IsPlanar` whether there is one: a 3D polyline with a corner 0.002 off the plane of the
others has none. `IntersectWith(other, DxfIntersect.ExtendThis)` gives the points where two entities meet, by the library's
shapes for them: the line from (0, 0, 0) to (10, 0, 0) meets the circle of radius 3 about (10, 0, 0) at (7, 0, 0), and, run
on as its infinite line, at (13, 0, 0) too; a ray runs back past its base point, an arc runs on as its circle, and an
open polyline by its end segments (an end segment of no length carries nothing on). A closed polyline, a SOLID and a 3DFACE meet along
their edges, not across their inside: the square 4 by 4 about the origin meets the line along the x axis at (-2, 0, 0) and
(2, 0, 0), and a line standing through its middle not at all. A polyline meets segment by segment, a point meets what it lies
on, and a pair the library cannot cross, a text among them, throws `NotSupportedException`. `BoundingBoxIntersectWith`
gives where the boxes of two entities meet.

### Entities under constraints

`TransformBy` of an entity of model or paper space under 2D constraints moves the values the constraint group holds of it,
as AutoCAD 2021 writes them: a block held by a constraint goes with its geometry, and the line of a constraint between two
points with its first. The library solves no constraint. Where the constraints are no longer met, a line moved without the
others it is tied to, or turned with a horizontal constraint on it, AutoCAD drops the constraints when it opens such a DXF
and keeps them of a DWG, where its AUDIT counts an error for an object of a tied pair moved alone. A length or a radius is
not solved after a scale.

An entity taken out of the plane of the constraints, a line moved 5 in z or a circle tilted, loses them when the drawing is
saved, as at AutoCAD 2021's MOVE: a dimensional constraint goes with its dimension and variable, and a geometry with no
constraint left goes too. Moving it back before the save does not bring them back. A line tilted about itself stays in the
plane and keeps them. A scale that differs along the axes of the plane keeps the nodes as they were.

A Fix goes with its entity too, so that the drawing stays consistent; AutoCAD 2021 keeps the point a Fix holds where it
was, even when all the objects are moved through its API: of a line from (0, 0) to (10, 0) held at its start and moved by
(3, 2) it makes one from (0, 0) to (13, 2), where the library's runs from (3, 2) to (13, 2), held at (3, 2).

## Curves

### Lines, circles, arcs and the rest

Lines, circles, arcs, ellipses, points, rays and xlines are [`DxfLine`](xref:GeometryHelper.Dxf.DxfLine), [`DxfCircle`](xref:GeometryHelper.Dxf.DxfCircle), [`DxfArc`](xref:GeometryHelper.Dxf.DxfArc), [`DxfEllipse`](xref:GeometryHelper.Dxf.DxfEllipse), [`DxfDBPoint`](xref:GeometryHelper.Dxf.DxfDBPoint),
[`DxfRay`](xref:GeometryHelper.Dxf.DxfRay) and [`DxfXline`](xref:GeometryHelper.Dxf.DxfXline), with AutoCAD's members. A CIRCLE whose groups 10, 20 and 30 are (10, 20, 5) on the extrusion
(0, 0, -1) has its `Center` at (-10, 20, -5), as AutoCAD gives it; setting `Normal` keeps that centre where it is in the
world. An arc's `StartAngle` and `EndAngle` are radians from nought up to 2 pi, written as degrees. On the ellipse with major
axis (10, 0, 0) and ratio 0.5, `StartParam` 0.7854 (pi / 4) is the point (7.071, 3.536, 0), whose `StartAngle` is 0.4636.
`new DxfArc(center, normal, 10, 0, Math.PI / 2)` then `db.ModelSpace.AppendEntity(arc)` adds a quarter circle.

### Lightweight polylines

A LWPOLYLINE is a [`DxfPolyline`](xref:GeometryHelper.Dxf.DxfPolyline): `pl.GetPoint2dAt(1)` is its second vertex in the plane of its normal, `pl.GetPoint3dAt(1)`
the same in the world (every vertex of a polyline of 10 000 in 15 ms), `pl.AddVertexAt(2, point, bulge, 0, 0)` puts one in, and `pl.SetBulgeAt(1, 1.0)` makes the segment
leaving it a half circle. A POLYLINE is a [`DxfPolyline2d`](xref:GeometryHelper.Dxf.DxfPolyline2d) or a [`DxfPolyline3d`](xref:GeometryHelper.Dxf.DxfPolyline3d), walked as AutoCAD walks one,
`foreach (DxfVertex2d v in polyline2d) v.Bulge = 0;`, and grows by `AppendVertex(new DxfVertex2d(point, 0, 0, 0, 0))`; a
vertex is written, put in or taken out as its own record, the others keeping their handles, and its `Owner` is the polyline. A SPLINE
is a [`DxfSpline`](xref:GeometryHelper.Dxf.DxfSpline) of its `Degree`, `ControlPoints`, `Knots`, `Weights` and `FitPoints`, a 3DFACE a [`DxfFace`](xref:GeometryHelper.Dxf.DxfFace)
(`GetVertexAt`, `IsEdgeVisibleAt`), a SOLID a [`DxfSolid`](xref:GeometryHelper.Dxf.DxfSolid) (`GetPointAt`), and the meshes a [`DxfPolyFaceMesh`](xref:GeometryHelper.Dxf.DxfPolyFaceMesh) and a
[`DxfPolygonMesh`](xref:GeometryHelper.Dxf.DxfPolygonMesh), whose vertices and face records are walked as their polyline's are. A point or face of a polyface mesh
erased keeps the mesh's counts and the faces' numbers of its points true.

### Walking a curve

A curve is a [`DxfCurve`](xref:GeometryHelper.Dxf.DxfCurve), walked as AutoCAD walks one: the line from (0, 0, 0) to (30, 40, 0) is 50 long, its parameter the
distance from its start; a circle or an arc is walked by its angle, an ellipse by its eccentric angle, a ray or an xline by
the distance from its base point, a polyline by the index of a vertex plus how far along its segment, and a spline by its knot
value. The polyline (0, 0), (10, 0), (10, 10) with a bulge of 1 on its second vertex is 25.71 long, and its parameter 1.5 is
(15, 5). The curves edit as AutoCAD's do, each result a new entity of the same look in no file, to be appended:

```csharp
DxfPolyline pl = db.ModelSpace.OfType<DxfPolyline>().First();
IReadOnlyList<DxfCurve> pieces = pl.GetSplitCurves(new[] { 1.5 });   // cut half way along the second segment
IReadOnlyList<DxfCurve> outer = pl.GetOffsetCurves(5.0);              // to the right of its way: a counter-clockwise loop grows
pl.Extend(pl.EndParam + 0.5);                                         // the last segment run on by half its length or angle
DxfSpline spline = pl.Spline;                                         // the spline that is exactly the polyline
DxfCurve flat = spline.GetOrthoProjectedCurve(new GeoPlane3(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1)));
```

### Cutting a curve

A segment cut keeps the part of its arc and its widths read off along it: the polyline above cut at 1.5 is (0, 0), (10, 0),
(15, 5) and (15, 5), (10, 10), each arc of bulge 0.414. An offset keeps arcs as arcs and runs the corners on until they meet,
as AutoCAD's OFFSETGAPTYPE 0; the square of side 10 running counter-clockwise offset by 1 is 12 by 12, running clockwise 8 by
8. A closed polyline that crosses itself has no offset, either way: `GetOffsetCurves` and `GetOffsetCurvesGivenPlaneNormal`
of a `DxfPolyline`, a `DxfPolyline2d` or a `DxfPolyline3d` give none and say why in one Debug line, as AutoCAD 2021 gives none
of a bow tie. It crosses itself where a side passes through another, coming from one side of it and leaving to the other: the
bow tie (-10, 1), (10, -1), (10, 1), (-10, -1) at the origin, and the square (0, 0), (6, 0.06), (4, 0.06), (10, 0), (10, 10),
(0, 10), whose first and third sides cross at (5, 0.05) and curl into a loop of 0.01 square units, which AutoCAD gave no
offset inwards and outwards one running out to x = 206 on a square 10 wide. A corner that only touches another side, both
its own sides on one side of it, as (5, 0) of (0, 0), (10, 0), (10, 10), (5, 0), (0, 10), is no crossing, nor is a spike
narrower than the point tolerance (1E-3) at its foot, nor a corner given twice: such a polyline, and an open one that crosses
itself, is offset as before. `Offset2.Offset` of a [`GeoPolygonArc2`](xref:GeometryHelper.Geometry.GeoPolygonArc2) that crosses itself is not changed by this: it reads the
loop even-odd, as it did. A polyline and a spline offset to that side, the right of their way seen from the tip of their normal, where an arc's
radius grows, as AutoCAD 2021 offsets them; a line, a ray and an xline to the left, as AutoCAD offsets a line: the line from
(0, 0, 0) to (30, 40, 0) offset by 5 runs from (-4, 3, 0). The exceptions
are an arc, a circle and an ellipse given a normal by `GetOffsetCurvesGivenPlaneNormal`: their radius grows with a distance
above nought whichever way the normal points, as AutoCAD offsets them by their radius, so that under the normal turned over an
arc and a polyline of that one arc offset to opposite sides. An ellipse is offset as the spline of the curve at the distance,
as AutoCAD gives one. A spline is offset piece by piece between its corners (knots standing as many times as its degree where
its direction turns), each piece a cubic fitted through points of the true offset, more of them only in the spans that need
them, until it keeps within 1E-3 of the true offset both ways. A span that does not keep within 1E-3 at 512 points is given
as fitted. Of degree 2 or more the pieces come out as curves of their own, an arc of the distance joining two outside a
corner, as AutoCAD 2021 gives them: the L of degree 2 from (0, 0) to (10, 0) to (10, 10) offset by 1 is a spline, a quarter
arc about (10, 0) and a spline, and by -1 two splines that end at (9, 1). A spline of degree one, which AutoCAD does not
offset, is one cubic that runs round or cuts back at each corner, and is refused (`InvalidOperationException`) where that
would cross itself.
The offset of a spline with no corner inside its domain, and of an ellipse, is trimmed as AutoCAD 2021 trims it: what comes
nearer the spline than the distance goes, and each part left is a spline of its own, in AutoCAD's order, so that
`GetOffsetCurves` gives one, several or none. The parabola of degree 2 on (0, 0), (10, 20), (20, 0) offset by 7 gives two
splines 6.87 long that meet at (10, 2.6), and by 20 none; of a closed spline only the parts that run round in a ring are
given. A spline with a corner inside its domain is trimmed the same way, its arcs too: the one of degree 2 on (0, 0),
(10, 20), (20, 0), (30, 0), (40, 0), with its corner at (20, 0), offset by 7 gives two splines that meet at (10, 2.6), an arc
about the corner and a spline, and by -7 two splines. The parts come in the order of the spline; a closed one
begins its ring, as AutoCAD's, after the last place before its start where the offset was cut off. `GetSelfIntersections(tolerance)` gives the points where a spline meets itself, worked out on
the curve: where it crosses itself, where an end stops on it and where it comes back to within the tolerance of where it has
been. The cubic on (0, 0), (30, 20), (-20, 20), (10, 0) gives the one point of its loop, on x = 5. Where the spline runs
along itself, as a circle gone round 30 times as one spline does, some points of the stretch are given, not the whole of it.
A spline is run on past an end as AutoCAD 2021 extends it: every old control point is kept (a curved quadratic is raised to cubic first), the seam knot's multiplicity is lowered to the degree p, a cubic transition span with E''(t) = A(1 - t/|A|) runs over [0, |A|], and beyond |A| (or from the end when A = 0) a straight tangent span follows; for example, the CV cubic (0, 0), (5, 10), (15, 10), (20, 0) on [0, 1] run on to x = 22 has 7 control points, end knot 1.158406063268 and end (22, -5.504363796068). Every curve gives the `Spline` that is exactly it (a circle of
radius 10 is the rational quadratic of 9 control points), but for a polyline of the plane fitted with a spline, which gives
the B-spline it is fitted with, on its frame, as AutoCAD 2021's `Polyline2d.Spline` does: the frame (0, 0), (10, 10),
(20, 0), (30, 10), (40, 0) fitted by a cubic gives the cubic of those 5 control points, not a spline through its 17 vertices
drawn. A curve projected keeps its kind where it can: a circle of
radius 10 on the floor projected along (0, 0, 1) onto the plane y + z = 0 is an ellipse of radii 14.14 and 10.

### Turning one polyline into another

`DxfPolyline.ConvertFrom(polyline2d, true)` and `ConvertTo(true)` turn a LWPOLYLINE into a POLYLINE of the plane and back
in its place, its handle, owner, look, extended data and extension dictionary kept, the old object erased, as AutoCAD hands
the object id over; with `false` the new polyline is made in no file and the old one kept. A polyline of the plane is
fitted with `CurveFit` (a pair of arcs on each segment through every vertex) or `SplineFit` (a uniform B-spline on its
vertices as a frame, of the header's SPLINETYPE, 5 quadratic or 6 cubic, and SPLINESEGS segments to each span), a 3D
polyline with `SplineFit`, the vertices of the curve kept after the first of the frame, as AutoCAD keeps them. `CurveFit`
is AutoCAD 2021's PEDIT Fit to 1E-11 in every vertex and bulge: the tangent at an end of an open polyline is that of the
circle through its first or last three vertices, and between, a blend of the two segments at the vertex weighted by the
turns at the vertices either side, so that on (0, 0), (100, 0), (100, 50), (0, 80) the tangent at (100, 0) is 64.41
degrees, not the 63.43 of the circle through it and its neighbours; a segment whose tangent at either end is within a
millionth of a radian of its line stays straight, with no vertex added, and two vertices on one point split the curve in
two there. A polygon mesh is smoothed with `SurfaceFit` (of SURFTYPE, SURFU and SURFV, spans each way, so that an open
mesh smoothed at 6 and 6 is given 7 rows of 7 points, `MSurfaceDensity` and `NSurfaceDensity` 7, standing after the first
point of the grid, as AutoCAD 2021's PEDIT makes them), each straightened by
`Straighten` or `ConvertToPolyType` / `ConvertToPolyMeshType`; the vertices of the frame keep their handles, and a
straightened mesh has `MSurfaceDensity` and `NSurfaceDensity` 0, as AutoCAD 2021 leaves it. The reader reads
a fitted polyline along the vertices the fitting made, and a smoothed mesh as its grid (AutoCAD 2021 reports an AUDIT error,
"Type mismatch", for a quadratic 3D polyline of its own, and reports the same for one the library fits). Every vertex of a POLYLINE carries
the polyline's layer, linetype, colour, lineweight, linetype scale, visibility, true colour and transparency, written on it
when it is made and when the polyline's are set, as AutoCAD keeps them (its AUDIT reports a vertex of another colour); a
face of a polyface mesh keeps a colour of its own.

### Splines

A spline is periodic (`IsPeriodic`) by the flag 2048 of its group 70 on a curve that runs on round its seam, as AutoCAD
2021 reads it: AutoCAD writes the flag 2 on its closed splines of a smooth seam too and reads no period from it, its
periodic cubic of 70 3115 being periodic and its closed cubic of 70 11 not, either turning into the other with the flag
2048 alone taken out or put in; its 2059 with a control point beside the seam moved by 5, a corner there, is not periodic.

A DXF holds a periodic spline in the periodic form: the control points of one period, a knot for each and one for its end,
and the flag 2. `DxfDatabase` reads such a record as AutoCAD 2021 does, clamped at its seam and flagged 2048 (the cubic of
(0, 0), (30, 0), (30, 15) and (20, 15) with the knots 0, 30, 45, 55 and 80 has 7 control points and 11 knots), and writes it
so again, and so it is in a DWG. A clamped record of a DXF loses the flag 2048 on opening, as AutoCAD reads it: that is
how AutoCAD saves its own periodic spline to a DXF, which it reads back as not periodic. With no fit points, a record
flagged 1024 is read with the flag 256 alone of the kinds of fit data (1064, 1067 and 3115 all as 1291 once clamped),
but with 64 or 128 it keeps that kind, as AutoCAD 2021 reads its own 1096, 1097, 1160 and 1161 back; and
the flags 8 and 16 of a DXF's spline of control points are worked out from its points where they are all in one height
and not flagged 8, or flagged 8 and not all in one height (a spline not flagged whose plane is tilted keeps its flags).
`Open(path)`, `Open(Stream)` and `Parse` read so, a spline with no handle too: AutoCAD's `entmake` of a clamped record
of the flag 2048 makes a spline that is not periodic, and of the periodic form a periodic one.
The seam is read as AutoCAD's periodic form is made: the curve unclamped at its start and at its end, the first degree of
its points the same as the degree a period on, within 1E-10, AutoCAD's own point tolerance, and 1E-14 of the spline's
size, one and its largest coordinate, for rounding (1E-11 of it from degree 4 on, where the unclamping loses more: a
periodic quintic of 8 points 1 500 from the origin, two of its knots 0.001 apart, unclamps 4.2E-9 off). AutoCAD's own periodic cubics are so to 1.3E-15 of their size, and
stay so scaled to millions or moved far from the origin; of its 2059 of size 61.5 with the control point beside the seam
moved, it read the seam off by 4.1E-11 as periodic and off by 4.1E-10 as not. NURBS data whose curve ends where it starts make a closed spline, the flag 1, and one that leaves its start in
the direction it reaches its end, within 1E-12 of a radian, the flag 2 too, whatever `closed` and `periodic` say, as
AutoCAD writes them: its closed cubic of 70 11 given its own data not periodic, or not closed, was saved 70 11 and read
closed, and with its seam turned by a hundred-millionth of a degree saved 70 9. `periodic` puts the flag 2
on any curve, as before, which `NurbsData.Periodic` and `FitData.Periodic` give back, and not the flag 2048, so that the
library's own periodic spline of 70 3 reads as not periodic, as AutoCAD read it; NURBS data set not periodic take the flag
2048 off. Where the record holds no fit points and the flag 1024 of its 70 is set, as AutoCAD saves a periodic spline it
fitted, `NumFitPoints`, `FitPoints`, `GetFitPointAt` and `FitData` give the points of the curve at its knots from its start
to its end, as AutoCAD gives them: (0, 0), (30, 0), (30, 15), (20, 15) and (0, 0) for its 3115 of the knots 0, 30, 45, 55
and 80; its fit data taken out (`SetNurbsData`, `PurgeFitData`) take the flag 1024 off, and `SetNurbsData` the flag 32
of fit data set as well, as AutoCAD saved its 3115 given its own data back 2059.

`GetGripPoints` and `GetStretchPoints` give what AutoCAD 2021 gives by those names, and `MoveGripPointsAt` and
`MoveStretchPointsAt` move them: the fit points of a spline with fit data, else its control points, of a periodic spline
those of one period. The periodic cubic of (0, 0), (10, 0), (15, 8) and (10, 16) with the knots 0, 30, 45, 55 and 80 has
these four for grips (and seven control points, clamped at its seam), and stays periodic, its knots and weights kept,
whichever is moved. Its `ControlPoints`, `SetControlPointAt` and `NumControlPoints` are those of the clamped record: a
tool that drags a periodic spline drags its grips.

A spline by control points, not periodic, whose ends meet smoothly stays smooth under `SetControlPointAt` and
`MoveGripPointsAt`, as AutoCAD 2021's: the seam takes the second and the last but one point along, and one of those moved
takes the seam to stand between them. Where the ends meet at a corner the one point moves, and a closed spline whose ends
part is closed no more.

A periodic spline of fit points does not stay one when they are edited, as AutoCAD 2021's does not: `SetFitPointAt`,
`InsertFitPointAt`, `RemoveFitPointAt` and a grip make it a closed spline of fit
points, its two tangents the derivative at the seam of the periodic curve. Of the periodic cubic through (0, 0), (30, 0),
(30, 15), (20, 15), (8, 22) and (0, 0) again, the point 1 set at (30, 5) gives the tangents (0.4475, -0.96) and the very
curve a periodic fit of the new points would give. `SetFitPointAt` and `RemoveFitPointAt` treat its first and last fit
point, the seam, as one; a grip moves its own point alone, and the moved point closes the spline after the other. `TransformBy`,
and `MoveStretchPointsAt` of every point, move it whole and leave it periodic. The closed spline so made, and any closed
spline of fit points not periodic, keeps its tangents when edited again, and opens where a point of its seam is moved alone
or a point is put before the first or after the last.

A spline whose points, control and fit, lie in one plane within 1E-10 is written with the flag 8 of group 70 (`IsPlanar`) and
the normal of the plane (210, 220, 230), and one whose points lie on a line with the flag 16 too, as AutoCAD 2021 writes
them: a cubic through (0, -20), (10, -10), (20, -20) and (30, -10) is 70 1064 with the normal (0, 0, 1), its four control
vertices 70 8, four on a line along X 70 24 (1080 as fit points), and a spline of no plane 1056 or 0 with no normal. They
are settled each time the points are given (the constructor, `SetNurbsData`, `NurbsData`, `FitData`, `ControlPoints`,
`SetControlPointAt`, `InsertKnot` and the fit-point edits), as AutoCAD's SPLINEDIT settles them: a vertex moved within the plane keeps
them, moved out of it takes the flag and the normal out. `TransformBy` settles them again after a transformation that does not
scale alike in all three directions (a stretch, a shear, a flattening onto a plane or a line); a move, a turn, a mirror or a scale
alike keeps the flags the record has. A spline read from a file keeps its flags until its points are
edited, and a normal it has is kept while the points lie square to it. The normal of a plane off the floor and the walls
is turned to the side its largest part is above nought on (`z` before `y` before `x` where they are equal), where AutoCAD's
turns with the order of the points. Offsets, area and flattening take the plane and the side they always did (a normal
carried is divided by its length, as one read from a file always was, so an offset may differ from before in its last digit);
a straight spline (flag 16) is offset in the plane through it nearest the floor, not in the vertical plane its normal names.
A zigzag whose points sum to no area, in a wall or a tilted plane, used to throw in `GetOffsetCurves` and now offsets in its
plane. A spline read from a DWG is flagged by the same rule.

### Helixes

A HELIX is read, of DXF and of DWG, as a `DxfHelix`: what AutoCAD's Properties show (`AxisBasePoint`, `StartPoint`,
`AxisVector`, `BaseRadius`, `TopRadius`, `Turns`, `TurnHeight`, `Height`, `CounterClockwise`, `Constrain`) and its spline,
`Spline`, which `GetGeometry`, the walking members and the closest point use. Setting one makes the spline again, keeping
what AutoCAD 2021 keeps: with `Constrain` at the turns, its default, 3 turns 40 high made 5 turns stay 40 high; at the turn
height they grow to 66.67. A move, a turn, a mirror or a scale alike along every axis carries the spline as it is (a scale
stretches `AxisVector`, as AutoCAD writes it), but a scale of a helix that keeps its turn height gives it more turns: 3
turns 40 high scaled by 2.5 are 7.5 turns 100 high, its spline made again. A scale unlike along the axes is refused, and
EXPLODE of an INSERT scaled so moves a helix to where its base point goes and keeps its shape, as AutoCAD 2021 does. For
STRETCH, `GetStretchPoints` gives the start point and the end point, and `MoveStretchPointsAt` moves them: a helix of radii
30 and 10 whose start moved by (5, 7) has radii 35.69 and 11.9; the start moves in the plane of the base only. A helix of a
block is drawn and measured by its INSERT as its spline, and `DxfReader` reads a HELIX as that spline. The spline made here
lies within 5E-6 of the radius of the true helix where the two radii are equal; one that widens lies further off, 1.5E-5 of
30 from radii 30 to 10 in 3 turns (AutoCAD's own 2.5E-2) and 2.4E-3 of 1000 from 1000 to 10 in an eighth of a turn. R12 has
no helix: saved so it is left out and said, as AutoCAD leaves it out.

A helix stays a helix when it is cut or turned round, as AutoCAD 2021's BREAK, TRIM and REVERSE leave it.
`GetSplitCurves` gives pieces of the same turn height, handedness and `Constrain`, each based where the axis is at the
height the piece starts at: radii 30 to 10, 40 high in 3 turns, cut in the middle, are two helixes of 1.5 turns, the
second based at (0, 0, 20). Their splines, joined again, run along the helix they were cut from. `ReverseCurve` bases it at
the old top of the axis, turns the axis over and swaps the radii: here from (0, 0, 40) along (0, 0, -1), radius 10 to 30.
`Explode` gives the spline, one SPLINE. `Area` is nought for a helix that rises, and for a flat one what its spline closes
with the chord: 4084.07 for radii 30 to 10 in 3 turns, where AutoCAD, measuring its own spline, says 4080.55.
`DxfSpline.JoinEntity` takes a helix; a helix takes nothing itself, and `GetOffsetCurves` refuses one.

`Turns`, `Height` and `TurnHeight` take nought where AutoCAD's Properties do, and a `Height` below nought turns the axis
over: -5 is 5 high along (0, 0, -1). An `AxisVector` set is made of unit length and puts the start into the plane of the
base: (2, 2, 2) on a helix from (30, 0, 0) starts it at (20, -10, -10). A new helix has turns above nought; set to nought
afterwards it keeps its data and has no shape: `EndPoint` is its `StartPoint`, as in AutoCAD, `GetGeometry` is empty,
`Area` nought, and the walking members, `Explode` and `GetSplitCurves` throw `InvalidOperationException`. Better leave none
in a drawing: a DWG with one opens in AutoCAD 2021, but AutoCAD cannot open the DWG it saves of it (ErrorStatus 53). Both
radii nought, an axis of no length and a height for a flat helix whose turn height stays are refused with
`ArgumentException`.

A file AutoCAD wrote after its own `AxisVector` was set holds a spline that is not the one of the helix's data. The
library draws, moves and explodes that spline as it is held (AutoCAD makes it anew from the data at MOVE, ROTATE, MIRROR
and SCALE), while a setting, `ReverseCurve` and `GetSplitCurves` here make it anew from the data.

```csharp
var helix = new DxfHelix(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0), new GeoVector3(0, 0, 1), 10, 3, 40.0 / 3);
database.ModelSpace.AppendEntity(helix);
helix.Turns = 5;
```

### Fit data

Fit data set (`FitData`) keep a closed spline closed and give it the flags 32 and 1024 of fit data, as AutoCAD 2021 saved
its closed cubic of 70 1035 given fit data 70 1067. Set periodic, they give AutoCAD's periodic cubic through the points
taken round, whatever degree they ask: each point on the curve at its knot, the knots the lengths of the chords, clamped
into as many control points as the points and 3, written 70 3115 with no fit points, tangents or fit tolerance, its points
at its knots being its fit points. Through (0, 0), (40, 1), (50, 30) and (10, 25) it runs over the knots 0, 40.01, 70.69,
111.00 and 137.93, its control points AutoCAD's to 1E-14; asked a degree 2 through (0, 0), (40, 0), (50, 30) and (10, 25),
AutoCAD wrote the same cubic as asked a degree 3, as the library does. Three points give the cubic too, of 3 control points
to a period, as AutoCAD fitted one through (0, 0), (30, 0) and (20, 15), and two a line there and back. Where two of the
points are one, within 1E-3, which make no periodic spline, it is the closed spline the library fits through them.

The length along a spline (`GetDistanceAtParameter`, `GetParameterAtDistance`, `GetPointAtDist`) is integrated span by span
about the middle of its control points, to some 1E-13 of it, and kept while the spline stands unchanged, so that a spline
1.5E6 from the origin is measured as one at it. AutoCAD 2021's own lengths are up to 8E-3 of the length off that (a rational
spline; 1E-5 and less for most).

`DisplayCVFrame` is AutoCAD's "Display CV frame", the flag 512 of group 70, read and written in a DXF and in a DWG of R2013
and later. AutoCAD 2021 writes it to a DXF while `CVSHOW` shows the frame and reads it from a DWG the library writes, not
from a DXF.

Fit data of the parameters `SqrtChord` or `Uniform` give the same cubics, open, closed or periodic, their knots going up by
the square root of each chord or by 1 from point to point: through (0, 0), (40, 1), (50, 30), (10, 25) and (-20, 40) one
step each, the knots 0 to 4 and AutoCAD 2021's control points to 3E-14. A DXF saved of such a spline read from a DWG, which
holds its fit points, leaves them out too: AutoCAD would fit them anew over the chord lengths. They are written as AutoCAD writes them, with no fit
points, tangents or fit tolerance and the flag 64 (`SqrtChord`) or 128 (`Uniform`) in place of the 32 of the chord, saved
70 1096 and 1160 (3147 and 3211 periodic), the points at their knots their fit points by the flag 1024. A spline reads its
parameters from its group 70 as AutoCAD read them: 64 the square root, 128 one step each, 256 its own
(`CustomParameterization`, a knot put in), else the chord; and where its fit points are the points at its knots and it is
not periodic, its derivatives at its ends are its tangents (`StartFitTangent` (7.01, -1.77, 0) for the square roots
through those five points), as AutoCAD read its own files and the library's. Parameters of the program's own are refused.

Fit data not periodic give AutoCAD 2021's cubic through the points, whatever degree they ask (it fitted degrees 1 to 5 all
as the cubic): each point on the curve at its knot, the knots the lengths of the chords from the first point, at an end
given a tangent the derivative there that tangent at the length it is given, and at an end given none the curve bent no
more, its second derivative nought. Through (0, 0), (30, 40) and (60, 0) it is the cubic of (0, 0), (10, 20), (30, 60),
(50, 20) and (60, 0) over the knots 0 to 100; through (0, 0) and (100, 0) the straight cubic of 4 points a third apart.
Through five points, alone or with tangents of length 1 or 5 (written as given, which AutoCAD keeps and fits by), the
control points are AutoCAD's to 1E-13. Points one after another within 1E-10 are one, as AutoCAD took two a trillionth
apart; a closed spline given no tangents has a corner at its seam (AutoCAD's 70 1065). A fit tolerance above 1E-10 is
written but not fitted to: AutoCAD fits a curve that passes near the points there, within 1.5 times the tolerance. AutoCAD
reads a SPLINE of fit points by fitting it so anew, whatever its control points, flags and degree (but one of the flag
2048, or of a fit tolerance above 1E-10): the reader and `DxfSpline` read it so where its control points are not that fit,
as AutoCAD read the closed cubics of 70 11 of the library's check 17-g (44 vertices at 10, where their control points gave
54), and as they are, to the bit, where they are, as AutoCAD's own are. Read so, its `Degree`, `ControlPoints`, `Knots`,
`Weights` (none), `IsRational`, `NumControlPoints` and `GetControlPointAt` are those of the cubic, as AutoCAD gave them:
a record of five fit points alone of degree 2 is of degree 3 and 7 control points, and one whose control point 1 was moved
gives the cubic's; an edit of its control points, knots, weights or degree, a knot put in or its fit data purged works on
the cubic, written to the record first. A move, turn or scale keeps the length of a tangent
(5 scaled by 2 stays 5); a control point or the knots set, or `UpdateFitData` (which AutoCAD 2021 leaves no fit data
after), take the fit data out, the flags 32 and 1024 with them (its 1064 is saved 8, its 3115 2059); a knot put in keeps
its fit points at its knots (70 1288), where fit points left in AutoCAD would fit anew of one control point fewer, and so
do `ModifyPositionAndTangent` (70 1288, a closed spline 1289) and the pieces of `GetSplitCurves`, as AutoCAD 2021 kept them.

### A spline's data whole

A spline gives and takes its `NurbsData` and `FitData` whole. `ElevateDegree` raises its degree, to 25 at most, with the curve kept to the
rounding, `InsertControlPointAt` and `RemoveControlPointAt` put a control point in and take one out with a knot,
`InsertFitPointAt`, `SetFitPointAt` and `RemoveFitPointAt` fit it anew through its points (its knots the lengths of the
chords, so that a spline through (0, 0, 0), (30, 40, 0) and (60, 0, 0) runs from 0 to 100), `ModifyPositionAndTangent`
makes it pass a point in a direction, `Rebuild` fits it again of another degree and count of points, and `ToPolyline` /
`ToPolylineWithPrecision` give the polyline along it. Made lines, it is AutoCAD 2021's: the spline's whole parameter range
halved until the spline's points halfway, a quarter and three quarters along each piece lie within max(1 / M, L / 10 000) /
(p + 1)^2 of its chord's, M the largest length of its second derivative, L its length and p the precision. The cubic on
(0, 0), (10, 10), (20, 10) and (30, 0), whose second derivative is 60 everywhere, gives 33, 65, 257, 1 025 and 4 097
vertices at 0, 1, 10, 30 and 99, and the cubics of two and three spans of the checks 50 and 78 at 0, 4 750 and 7 562 at
99, as AutoCAD gives them; so do a quadratic of three spans and a cubic of a double knot (29 and 76 vertices at 0), a
quintic Bezier (86 at 0 and 7 929 at 99, the same ten times its size), a hairpin cubic 100 by 1 (129 at 0 over the knots
0 to 1, where its length decides, and 5 over 0 to 100), and an S whose middle lies on its chord (173 at 0). Of AutoCAD's
156 counts at hand 148 are the rule's, the 8 others within 3, of rational cubics and the S at 20 (1 378 at 10 where AutoCAD
gives 1 377): AutoCAD measures their length a little longer than it is, by 2E-4 for the rational ones, and with its own
lengths the rule gives all eight. A spline not periodic of n control points is cut instead into (n - 3) + (n - 2) k pieces
even in its parameter, k half the precision rounded down, where that gives more pieces than the halving, as AutoCAD 2021
cut its closed cubics, of fit points or not, and its open curves of few pieces: the straight cubic of 4 points is one
segment at 0 and 1 and three at 2 and 3, the quintic Bezier over 0 to 50 three at 0, and the closed cubic through
(0, 0), (40, 0), (40.5, 0.5), (50, 30) and (10, 25) five at 0, (0, 0), (40.5, 0.5), (49.32, 14.74), (50, 30) and
(10.71, 25.63), with no last vertex on its first; of a closed spline of fit points, its knots stand in place there too,
as many as its vertices less two. Otherwise a closed spline has its last vertex on its first, the polyline closed; one closed or of the flag 2 of its 70 that
runs through fit points has each of its knots, one after another, in the place of the vertex nearest it, the later of two as near, a
knot taking the place another took before it: the closed cubic through (0, 0), (40, 0), (50, 30) and (10, 25), its knots
the lengths of the chords, is those four points and the first again at 0, its 48 vertices at 10 the range's 64ths with the
knot 40 in the place of the 64th at 39.05, as AutoCAD 2021 gave them. So does one AutoCAD keeps by its fit points, the flag
1024 of its 70 set (3115 for a periodic cubic), though its DXF holds no fit points, as AutoCAD read its own again. The same
cubic of no fit points and no flag 1024, its 70 of 3 or 11, is the halving alone, (0, 0), (34.42, -3.51), (50.86, 28.40), (18.15, 30.49) and the first again at 0, as AutoCAD
2021 gave it too; the arcs are bent as the pieces the halving made. Made
arcs, for a flat spline, it has the same vertices, each segment the arc that turns as the spline's
tangent turns along it, its bulge the tangent of a quarter of that turn, as AutoCAD 2021 makes them: the cubic of one span
at 0 gives 33 vertices, its first arc, from (0, 0) to (0.9375, 0.908), of bulge -0.00806, the tangent turning from 45
degrees to 43.15.

`ToPolyline(n)` is the library's own reading of a count: n vertices set evenly along the spline's length, each segment a
line or the arc through the spline's point halfway along it. AutoCAD 2021's `ToPolyline(n)` keeps a different promise: it
was seen to give the cubic of one span 33 vertices for every n from 2 to 50 and 65 for 99, the cubic of two spans 50 for
every n from 3 to 99, and the cubic of three spans 78 for every n from 4 to 99, about what it gives at precision 0, and to
refuse the smaller n (2 for two spans, 2 and 3 for three) with `eInvalidInput`.

### Joining curves

Curves are joined as AutoCAD's JOIN joins them, by `JoinEntity(other)` and `JoinEntities(others)` of the entity they join
into: its record is written anew to run over them, and the others are left as they are, for the caller to erase. A
`DxfLine` takes lines along its line, gaps and overlaps and all, and runs from the lowest of their ends to the highest: the
line from (0, 0, 0) to (10, 0, 0) joined to the one from (25, 0, 0) to (15, 0, 0) runs to (25, 0, 0). A `DxfArc` takes arcs
of its circle, and a `DxfEllipse` elliptical arcs of its ellipse, counter-clockwise from its start, the gaps filled: the
quarter from 0 to pi / 2 joined to the arc from pi to 3 pi / 2 runs to 3 pi / 2; one that would make it whole is refused,
as AutoCAD makes a CIRCLE of it. Several arcs are taken in the order of their starts counter-clockwise from the source's
end, so that the order they are given in changes nothing. The gaps follow the JOIN command: that AutoCAD's `JoinEntity`
fills them too is not confirmed. A `DxfPolyline` or `DxfPolyline2d` takes lines, arcs and polylines of its plane, the whole
of each arc within the tolerance of it, end to end at either end, each turned to run on along it, an arc as a bulge, a
polyline with its bulges and widths: the polyline (0, 0), (10, 0) joined to the half circle of radius 5 about (10, 5) from
(10, 0) is (0, 0), (10, 0), (10, 10) with a bulge of 1 on its second vertex. A `DxfPolyline3d` takes lines and polylines
with no arc, in any plane, as AutoCAD's JOIN makes a spline of one joined to a curve; a `DxfSpline` takes lines, arcs,
elliptical arcs, polylines and splines, as their `Spline`, all raised to the highest degree among them and given by their
control points. Ends meet within 0.001 in space, the point tolerance of `Tolerance.Default`, and where they come back
together the polyline or spline is closed. `JoinEntities` chains its pieces on from the entity's end, then back from its
start, the one of lowest index each time, and gives the indices of those joined: the four sides of a square given in any
order close a polyline of one of them. A piece that would run back over the one at the end it meets is left out, as a line
drawn twice is: the line from (10, 0) back to (0, 0) does not close the polyline (0, 0), (10, 0) into a loop of no area. A
closed curve, a fitted polyline and a polyline of no vertices are not joined, and a POLYLINE's vertices are written anew,
each with a handle of its own.

### Regions

A REGION is flat ACIS data, and the library writes and reads it for the faces AutoCAD's REGION command makes: loops of lines,
arcs, circles, ellipses, splines and polylines with bulges, an outer loop and its holes.
[`DxfRegionShape.Create(outer, holes, tolerance)`](xref:GeometryHelper.Dxf.DxfRegionShape) takes the curves of each loop in any
order and any way round, joins them end to end within the point tolerance, runs the outer loop counter-clockwise about the
normal of its plane (+Z for a loop lying on the XY plane, which it turns over if it was drawn clockwise) and each hole
clockwise, and refuses a loop that does not close or does not lie in the plane of the others with `ArgumentException`, and a
hole that goes outside the outer loop or over another hole (a hole may touch them). A box
40 by 30 with a hole of radius 5 has area 1 121.46 and perimeter 171.42, the two numbers AutoCAD's `Region.Area` and
`Region.Perimeter` give for it; `shape.Loops` lists the hole first, then the box, each with its `Curves` as new entities.

`DxfUnknownEntity.CreateRegion(shape, database)` makes the REGION for a drawing, to be added with `AppendEntity`, its data
written as AutoCAD 2021 writes it for the drawing's version: SAT text in groups 1 for R2000 (ACIS 4.00), R2004, R2007 and R2010
(ASM 208, 212 and 215), each character but a space written 0x9F less and a caret followed by a space, and for R2013 and R2018
binary SAB in a record of the section ACDSDATA under the entity's handle, the entity naming it by a GUID (group 2). AutoCAD 2021
opens the regions written for each of the six versions, and the same drawing written as a DWG of R2018, with `AUDIT` finding
0 errors, and `LIST` gives the area and perimeter the shape has. A region made for one version and added to a drawing of
another throws `ArgumentException`, and a drawing before R2000 `NotSupportedException`.

`GetRegionShape()` reads the shape of a REGION back, from the SAT of its groups or the SAB of the data store, whoever wrote
it: the regions of AutoCAD 2021's own DXF of R2000 to R2018 read to AutoCAD's area and perimeter, those it made by a boolean
(its R2000 data cuts an arc out of the ellipse of its whole turn by the two vertices of the edge, which the reader follows)
and those it moved, turned or mirrored (AutoCAD keeps a `transform` record beside the geometry, which the reader applies: the
notch of a box 40 by 30 moved by (100, 50) has its arc about (140, 65), mirrored across x = 50 its normal (0, 0, 1) and
its loop run back). It is null for a region whose body is not flat faces of lines, arcs of ellipses and splines (a face
on a cone, say). `Explode()` gives a region's curves as AutoCAD's does: a box with a hole a circle and four lines,
the hole first, a stadium two lines and two arcs, a whole ellipse an ellipse whose major axis runs from its centre away from
where the loop starts, and the parameter from -pi to pi, an arc counter-clockwise about the face's normal whichever way its
loop runs (the notch a circle cuts in a box is one arc from its far end to its near one), a line in the direction of its edge,
each with the region's look; a region of several faces breaks into a REGION for each face. AutoCAD 2021's `Explode` and the
library's were compared for 744 regions of its own and of the library's, in each of the six versions, booleans, moved and
mirrored ones, tilted and elliptical ones among them, and agree in every curve, point and axis.

A region is moved as AutoCAD moves one: `TransformBy` and `GetTransformedCopy` of a REGION (and so MOVE, ROTATE, SCALE, MIRROR
and COPY of the presenter) take a transformation that scales alike in every direction, move every edge and plane, take the normal
where the transformation takes it (a region on the XY plane mirrored across x = 50 keeps the normal (0, 0, 1), and one
mirrored across the XY plane has (0, 0, -1), as AutoCAD's do), run the loops back under a mirror, and write the ACIS data anew for the drawing's version, in the groups of the entity or in
the record of the data store it has; a transformation that scales more one way than another, or shears, throws
`NotSupportedException`, as AutoCAD refuses it with `eCannotScaleNonUniformly`. A copy (`Clone`, `GetTransformedCopy`) has
the data of its own, a GUID of its own in R2013 and R2018 and a record of its own once it is added, and one added to a
drawing of another version has its data written for that version; a region made by `CreateRegion` for one version is still
refused by another. `SetRegionShape(shape)` gives a region another shape in place, its handle and look kept.

`DxfRegionShape.Unite`, `Subtract` and `Intersect` combine shapes in one plane (`IsCoplanarWith` tells whether two lie in
one) as AutoCAD's `BooleanOperation` does, the answer keeping arcs and ellipses as arcs and ellipses: a box 40 by 30 united
with a circle of radius 10 on its right edge has area 1 357.08 and perimeter 151.42 and one loop of five lines and an arc of
the circle, less that circle 1 042.92, a lens of two circles of radius 10 ten apart 122.84. The library's booleans know only
straight edges, so each curve is cut into chords (a circle on a grid of angles that depends on its radius alone, so that two
regions sharing an arc cut it alike and leave no sliver), the booleans are run on the chords, and each edge of the answer is
traced back to the curve it lies on: a run of edges on one circle is an arc of it between exact ends, found by Newton's
method as the meeting of the two curves, or the end of an input edge where one lies within the point tolerance. A box and a
circle far apart are one shape of two faces, as AutoCAD keeps them (a region of two lumps, written as SAT and SAB like any
other and opened by AutoCAD 2021 in all six versions); the answer is null where nothing is left. The area, perimeter and
region count were compared with AutoCAD 2021's `BooleanOperation` for the union of a box with a circle on its edge, far away
from it, inside it and with two, the difference with a notch, a hole and two holes, the intersection of two circles, of a box
and an ellipse and of three shapes, a frame with an island, and agree to the sixth place.

The curves of a loop may end apart within the point tolerance: the area of a loop, of a region or of a HATCH, is that
of the curves with the straight piece from each end to the next start, wherever the drawing lies, at (10 000 000, 7 000 000)
as at (0, 0). AutoCAD 2021 makes a region of ends 0.000001 apart and of none 0.00001 apart or more.

A spline bounds a region as the spline it is, never as chords. The closed spline AutoCAD fits through (0, 0), (20, 5),
(25, 20), (10, 30) and (-5, 15) is a region of area 741.6562 (AutoCAD 2021) and perimeter 97.4076; `Area` and `Perimeter`
are integrals along the curve (741.6566, AutoCAD's own figures being within 2E-5 of them). `Create` takes any `DxfSpline`,
open or closed, fit or control points, rational or periodic, and refuses as AutoCAD's REGION does one that crosses itself
or touches itself; one with a cusp is refused too, where AutoCAD approximates it with a spline of 129 control points. The booleans
cut a spline at the points where it meets the other curves and keep the pieces as splines over the knots between, so that
the union of that closed spline and a circle of radius 8 about (25, 20) is an arc and two splines, the closed one left in
two at its seam, as AutoCAD leaves it. Two regions that share part of a spline are united along it, the first one's piece
kept to its end. `Explode` gives a spline edge as a `DxfSpline` in the direction of its edge (flags 11 for a periodic one
taken whole, 8 for a piece). Of 100 random shapes (splines of degree 1 to 5, rational ones among them, alone, with lines,
and united, subtracted and intersected) AutoCAD 2021's area is within 1.6E-5, its perimeter within 1.3E-7 and its centroid
within 0.002 of the integral along the library's curves. The pieces of a second region that a subtraction or an
intersection keeps can come out of AutoCAD's `Explode` the other way round than the library's. A spline of degree one is
straight between its knots and is combined as the lines it is. An intersection thinner than the point tolerance is nothing,
where AutoCAD can keep a sliver of it; one thicker is kept, as AutoCAD keeps it: two circles of radius 1 000 that overlap by
0.002 have a lens of area 0.00377, two of radius 5 000 000 one of 0.267. Where the answer cannot be traced back to the
splines, its area then not that of the chords it was found with, the booleans are run once more on outlines cut at every
meeting of their curves, and throw an `ArgumentException` rather than give a wrong shape where that fails too.
Two corners of an answer within the point tolerance of each other are one: two triangles that meet there are two loops. What
is no thicker than about the tolerance is nothing: a triangle less a copy of itself moved by 0.0005 is empty, where AutoCAD
2021 keeps a sliver of 0.94 square units of one 1 900 wide.

A drawing saved in another version (`DxfDatabase.Save(path, version)`) has the data of each region written for the
version: a region of SAT text goes to the data store at R2013 and back, R2013 to R2018 and the texts of R2000, R2004, R2007
and R2010 into one another, as AutoCAD 2021 gives it in each; a region whose body the library does not read is kept as it
was going between texts and left out going below R2013, as any other body. A region in a DWG is written in the form of its version: the
ACIS 4.00 text of R2000, the SAB in the entity of R2004, R2007 and R2010, the data store of R2013 and R2018. Six regions
written to R2000, and from there to R2018, have the area and perimeter AutoCAD 2021 gives the originals.

### The wires of a solid

The library gives no `GetGeometry` shapes for a 3DSOLID, a BODY or a surface (their faces and triangles are below); their `GeometricExtents`, and a REGION's, is the box of their faces, which `UpdateExt` counts. A body inside an INSERT counts where the INSERT puts it, turned, mirrored or scaled unevenly, as AutoCAD 2021 boxes it: a box 10 by 20 by 30 inserted at (100, 0, 0), scaled 3 along y and turned 30 degrees, fills x from 70 to 108.66. A sphere scaled unevenly is boxed exactly here, where AutoCAD's box is up to 0.04 inside it on one of radius 24. A face on a spline counts by its control points, so that the box of a spline sweep, a loft or a helix sweep may differ from AutoCAD's: by some hundredths of a millimetre on most, by 5 on 158 for one loft through three circles. And `DxfUnknownEntity.GetWireframe(isolines, tolerance)` gives
the wires AutoCAD 2021 draws them (and a REGION) by in its 2D Wireframe style, as curves in the coordinates of the entity's
owner:

```csharp
DxfWireframe wires = solid.GetWireframe(database.Isolines, Tolerance.Default);
// wires.Edges, wires.Isolines: DxfLine, DxfCircle, DxfArc, DxfEllipse, DxfSpline
// wires.Extents: the box of the faces; wires.Skipped: what was not read, by name and count
```

Every edge is given once. A box 30 by 20 by 10 has 12 edges and no isolines; a cylinder 2 circles and, at ISOLINES 4, four
lines up its side; a sphere of radius 15 no edge and seven curves. The isolines are cut to their faces, so those of a
cylinder stop at a hole through its side. A surface is drawn by its own U and V isolines (groups 71 and 72) whatever ISOLINES
is. A face on a spline has ISOLINES less 4 lines each way, none at 4.

The member keeps nothing: it reads the data again on each call, about 0.15 ms for a box, 1.5 ms for a cylinder with a hole
across it, 0.3 s for one with 500, so an application that draws them keeps the result while the entity and ISOLINES do not
change. When a solid is moved, turned, mirrored or scaled evenly, its new wires are the old ones transformed alike
(`GetTransformedCopy` of each curve), so nothing need be read again but for `Extents`. AutoCAD's object snaps END, MID, CEN
and QUA work on the edges and not on the isolines. Silhouettes (`DISPSILH`) depend on the view and are not given. The data of
one body is read for at most five million control points and its loops walked in three million steps; what is past that, and a
face its own edges do not lie on (`face`), is told in `Skipped`.

For 63 shapes drawn by AutoCAD 2021 at ISOLINES 8, and 48 more, cut, holed, rounded and shelled, at 1, 2, 4, 8, 12 and 30,
saved as DXF of R2000 to R2018 (and, the solids and regions, as DWG), the
isolines are those AutoCAD keeps in its DWG of R2018, with these exceptions:

- The data of R2000 gives an extruded or a turned spline no spline surface: its isolines are told in `Skipped` as
  `spline-surface`, its edges are given.
- At an odd ISOLINES AutoCAD starts some whole faces elsewhere than the library does: a cone to its point, an elliptical
  cylinder and a hole half a turn on, a sphere cut by a plane a quarter turn on (which shows at 2 and at 30 too). The
  meridians of a sphere cut aslant start elsewhere at any ISOLINES.
- An isoline that runs along an edge is drawn there too, a line of its own, as AutoCAD draws it: a sphere of radius 8
  with a box added at its corner has 10 isolines at ISOLINES 4. A meridian that runs through a corner of its face is cut
  there into two pieces, as AutoCAD cuts it; a circle through one corner stays one.
- The lines each way across a spline face cut aslant lie up to 0.07 from AutoCAD's, which bounds the face a little wide.
- The box of a face on a spline is that of the control points of what its cut leaves of its surface, as AutoCAD's is to within
  0.04 in the data of R2018 and 0.17 in that of R2007, whose splines are approximated. AutoCAD bounds a torus cut in two by
  the whole torus; the library by what is left. The box of a spring stops up to 1.4 short of AutoCAD's.

### Faces, EXPLODE and triangles

`DxfUnknownEntity.GetBodyFaces(tolerance)` gives the faces of a 3DSOLID, a BODY, a REGION or a surface: for each the kind of
its surface (plane, cylinder, cone, sphere, torus or B-spline) with its numbers, whether it faces against the surface's own
normal (the wall of a hole does) and the loops of its edges, as curves in the coordinates of the entity's owner. A face whose
surface is not read is left out and named in `Skipped`.

```csharp
foreach (DxfBodyFace face in solid.GetBodyFaces(Tolerance.Default).Faces)
{
    Console.WriteLine($"{face.Kind} radius {face.Radius}, {face.Loops.Count} loops");
}
```

`Explode()` of a 3DSOLID gives, as AutoCAD 2021's, a REGION for each flat face and a SURFACE for each curved one, in the
order of its data, each holding the face's own records (spline edges too): a box 10 by 20 by 30 gives six regions of 200,
200, 300, 600, 300 and 600, and a cylinder a SURFACE of 942.48 and two regions of 78.54. A solid with a face that is not
read is refused whole.

`GetTriangles(chordTolerance, tolerance)` cuts the faces into triangles whose chords stand no further off the surface than
the chord tolerance, the edges between two faces sampled once, so that a solid's triangles close. At 0.005 the 18 solids
AutoCAD made for the tests close and fill the volume of its MASSPROP within the area times 0.006. A 3DSOLID whose triangles
do not close is refused rather than given open, and so is a face that cannot be cut within the chord tolerance, as some
spline surfaces cannot. A closed spline surface whose loops are its seam alone (a sphere turned into splines) is
cut whole. A cylinder or a cone keeps long
triangles along its straight way, however it is cut: a cylinder sliced aslant at a chord of 0.005 is 302 triangles, where
AutoCAD's STLOUT writes 392. `StlWriter` writes them as an STL
file, binary or text:

```csharp
new StlWriter().Add(solid.GetTriangles(0.01, Tolerance.Default)).Save("part.stl", true);
```

AutoCAD's STLOUT counts its triangles by FACETRES, not by a chord: 108, 216 and 484 for a cylinder of radius 5 and height
30 at FACETRES 0.5, 2 and 10, and 1 368, 5 624 and 28 560 for a sphere of radius 8. It moves a solid that reaches below
zero up to the positive side along those axes; the writer writes coordinates as given.

### Primitives of solids

A 3DSOLID drawn with its history (`SOLIDHIST` 1) that is still a box, wedge, cylinder, cone, sphere, torus or pyramid
gives it as a [`DxfSolidPrimitive`](xref:GeometryHelper.Dxf.DxfSolidPrimitive), with the sizes AutoCAD 2021's properties
name. Set, the body is made again where the solid stands, its base (`SolidPosition`, of a sphere and a torus the centre)
kept:

```csharp
DxfSolidPrimitive box = solid.GetSolidPrimitive();   // null for a union, an extrusion, a solid with no history
box.Height = 40;                                     // below nought turns it over, down from its base
solid.SetSolidPrimitive(box);
```

A size the kind has not reads as `double.NaN`, and so do `Radius` of a cone and of an elliptical cylinder and the two
radii of an elliptical cone (`BaseRadius` set makes its base a circle). `BaseRadius` and `TopRadius` of a pyramid are those of the circle inside
its base and top, and its corners stay on their circle when `Sides` changes: 4 sides of base radius 10 set to 6 have
12.247. What AutoCAD refuses is refused: a size of 0.000001 or less, fewer than 3 or more than 64 sides, and a pyramid
cut short made pointed. A height below nought turns the solid over; a wedge's length or width below nought mirrors it, and
a torus radius below nought, by less than the tube radius, makes a lemon. A torus whose tube is thicker than its radius is
pointed where it crosses itself. A union, a fillet or a move off the axes by an uneven scale leaves no primitive, and a
drawing before R2007 holds no history.

### Surfaces

The seven surfaces (SURFACE, PLANESURFACE, NURBSURFACE, EXTRUDEDSURFACE, REVOLVEDSURFACE, LOFTEDSURFACE, SWEPTSURFACE) have
no class of their own: each is a `DxfUnknownEntity` with its groups, read from a DXF and from a DWG alike (see
[DWG](dwg.md#surfaces)). `TransformBy` moves, turns, mirrors and scales alike along the axes all seven; an extruded,
revolved, lofted or swept one has the matrices and the curves it was made from moved with its body (see
[Editing rules](rules.md#editing-rules)). The time goes with the size of the ACIS
data: on .NET 10, 1 000 surfaces of lines, circles and arcs are moved in 0.2 s, 1 000 swept and lofted along ellipses and
splines in 1.1 s in the data of R2018 and in 3.2 s in the text of R2010.

### What it costs

What it costs: a vertex of a POLYLINE appended or set one at a time costs about the same however many the polyline has, 20 000
appended one by one in a fifth of a second and 10 000 points of a polyface mesh in a twentieth; a LWPOLYLINE's vertex put in,
set or taken out rewrites only that vertex's groups and the count, 10 000 put in one by one in 0.8 s and set one by one in
1.2 s; moving a polyline of 2 000 vertices writes them in one pass, 50 milliseconds; straightening a fitted polyline or
desmoothing a mesh takes the made vertices out in one writing, 90 000 in 0.6 s; a spline of 200 spans made a polyline of 100
vertices takes 0.04 s, and one of 1 000 spans is rebuilt of 5 000 control points in 0.05 s; 10 000 lines in any order are
joined into a LWPOLYLINE in 0.23 s and into a SPLINE in 0.19 s, all on .NET 10.

## Typed shapes

### The kinds given

Each class gives its shape as the library's, typed, by the names CadConvert gives AutoCAD's: `line.ToGeoLine3()` where
`GetGeCurve()` gives an `object` to be cast. A conversion of space (`...3`) is the shape `GetGeometry()` gives, to the bit;
one of the plane (`...2`) is what `DxfReader` reads with `PlanAs2D`, to the bit, within the default tolerance or the one
given (`ToGeoLine2(tolerance)`). An entity that does not lie on the floor, its heights not all nought or, in the system of
its extrusion, its extrusion more than 1E-10 off (0, 0, 1) and (0, 0, -1), is refused with an `InvalidOperationException` rather than
flattened: the line from (0, 0, 0) to (100, 50, 0) is the [`GeoLine2`](xref:GeometryHelper.Geometry.GeoLine2) from (0, 0) to (100, 50), and with a z of 5 at one end
`ToGeoLine2` refuses it, where CadConvert's drops z. On (0, 0, -1), as AutoCAD writes a mirrored entity, x is turned over,
an arc runs clockwise and a bulge is negated, as the reader reads them. So is an entity with no shape, with the reader's
reason (a LINE of no length, an ELLIPSE of no axis, a number that is not finite), and one that is erased.

| Class | Of space | Of the plane |
|---|---|---|
| `DxfLine`, `DxfCircle`, `DxfArc` | `ToGeoLine3`, `ToGeoCircle3`, `ToGeoArc3` | `ToGeoLine2`, `ToGeoCircle2`, `ToGeoArc2` |
| `DxfEllipse` | `ToGeoEllipse3` of a whole one, `ToGeoSpline3` of a part | `ToGeoEllipse2`, `ToGeoSpline2` |
| `DxfRay`, `DxfXline`, `DxfSpline`, `DxfDBPoint` | `ToGeoRay3`, `ToGeoXLine3`, `ToGeoSpline3`, `ToGeoPoint3` | `ToGeoRay2`, `ToGeoXLine2`, `ToGeoSpline2`, `ToGeoPoint2` |
| `DxfPolyline`, `DxfPolyline2d` | `ToGeoPolyline3`, `ToGeoPolylineArc3`, `ToGeoPolygon3`, `ToGeoPolygonArc3` | `ToGeoPolyline2`, `ToGeoPolylineArc2`, `ToGeoPolygon2`, `ToGeoPolygonArc2` |
| `DxfPolyline3d` | `ToGeoPolyline3`, `ToGeoPolygon3` | `ToGeoPolyline2`, `ToGeoPolygon2` |
| [`DxfLeader`](xref:GeometryHelper.Dxf.DxfLeader) | `ToGeoPolyline3` of a straight one, `ToGeoSpline3` of a splined one | `ToGeoPolyline2`, `ToGeoSpline2` |
| `DxfFace`, `DxfSolid` | `ToGeoPolygon3` | `ToGeoPolygon2` |

### Polylines

A polyline is given as the kind asked for, as CadConvert gives one, built by the reader's own chain and loop. A loop
(`...Polygon...`) joins its last vertex to its first whether the polyline is closed or not, the bulge of the last vertex that
of the closing edge, and is refused where it encloses no area (three vertices on a line) or, in space, does not lie in one
plane. A chain (`...Polyline...`) of a closed polyline runs on back to its first vertex. The straight kinds refuse a polyline
with an arc, its arcs never cut into chords here, and the kinds with arcs give one with none, every bulge nought. A vertex on
the one before it is left out and a closed polyline of two vertices with an arc has its first arc halved, as the reader
reads them; a polyline fitted with a spline is read through the vertices of the spline drawn, its frame left out, and its
widths are no part of the shape. A 3DFACE is the polygon of its corners where they are in one plane, and refused where the
reader cuts it into two triangles; a SOLID is its corners in DXF's order 1, 2, 4, 3. An ELLIPSE whole is a [`GeoEllipse3`](xref:GeometryHelper.Geometry.GeoEllipse3)
and a part of one the spline that is exactly that part, each refusing the other (`Spline` gives a whole one as a spline).
`GetLineSegment2dAt` and `GetArcSegment2dAt` of a `DxfPolyline` give a segment in the system of its normal, of the vertices
of `GetPoint2dAt` and the arc as its bulge turns there, as AutoCAD's do: on a tilted or mirrored normal, the segment of
`GetLineSegmentAt` or `GetArcSegmentAt` taken into that system.

### The way back

The way back, `SetFromGeCurve`, takes the shape of the plane too, written at z = 0 on the normal (0, 0, 1) as [`DxfWriter`](xref:GeometryHelper.Dxf.DxfWriter)
writes it, and `ToGeoX2()` gives it back to the bit, but the angles of an arc, which go through degrees; a clockwise
[`GeoArc2`](xref:GeometryHelper.Geometry.GeoArc2) comes back counter-clockwise over the same points. A `DxfPolyline` takes a [`GeoPolyline2`](xref:GeometryHelper.Geometry.GeoPolyline2), [`GeoPolylineArc2`](xref:GeometryHelper.Geometry.GeoPolylineArc2),
[`GeoPolygon2`](xref:GeometryHelper.Geometry.GeoPolygon2) or `GeoPolygonArc2` (closed for a loop), or the same of space; a `DxfPolyline2d` the same, written as a
POLYLINE of the plane; a `DxfPolyline3d` a [`GeoPolyline3`](xref:GeometryHelper.Geometry.GeoPolyline3) or [`GeoPolygon3`](xref:GeometryHelper.Geometry.GeoPolygon3), or a `GeoPolyline2` or `GeoPolygon2` at
z = 0. A chain or loop of space whose every vertex is within the point tolerance of the plane through its first vertex
square to the polyline's own normal, and no point of its arcs further off it than the planar tolerance, is written in the
system of that normal (a half circle of radius 100 turned 0.001 out of that plane stands 0.1 off it, and is written in its
own plane instead), so a polyline
mirrored on (0, 0, -1) given its loop edited in its plane stays mirrored, and a chain on one line has a plane to be in: the
LWPOLYLINE (0, 0), (10, 0) at the elevation 5 takes the chain from (0, 0, 5) to (20, 0, 5) and gives it back from
`ToGeoPolyline3()` to the bit. Any other is written in the system of the plane it lies in, its normal turned up; the chain
from (0, 0, 0) to (10 000, 0, 0.1) on a polyline of the normal (0, 0, 1), on one line and 0.1 off the polyline's plane, lies
in no plane and is refused rather than flattened. The handle, layer, look, thickness and extended data are kept. Where the
shape is written anew a polyline's widths, linetype generation and fitting are not kept; a shape written as the shape it has
now is written, as the one `GetGeometry()` gives, leaves it as it is, widths and fitting and all. What the entity's type
cannot hold is refused with an `ArgumentException`: a face with holes, a chain of space bent out of one plane for a
polyline of the plane. `CreateFromGeCurve` makes the curve of a shape of the plane as of one of space.

```csharp
DxfDatabase db = DxfDatabase.Open("plan.dxf");
DxfPolyline plate = db.ModelSpace.OfType<DxfPolyline>().First(p => p.Closed);
GeoPolygonArc2 outline = plate.ToGeoPolygonArc2();                 // refused where the plate does not lie on the floor
GeoPolygonArc2 grown = outline.Offset(5.0, Tolerance.Default)[0];  // 5 outwards, its arcs kept
plate.SetFromGeCurve(grown);                                       // the same handle, layer and look
db.Save("plan-grown.dxf");
```

A conversion of space at the default tolerance gives the shape `GetGeometry()` keeps; one of the plane, or one of a
polyline of a kind other than the file's, reads the record anew.

## See also

- [Editing rules and what the model does not do](rules.md): how each class moves and explodes.
- [AutoCAD and GeometryHelper](autocad.md).
- [How do I](../howto.md).
