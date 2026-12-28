# Editing rules and what the model does not do

The rules every class keeps when the drawing is edited: what a setter writes, appending, erasing, moving, exploding,
copying and versions; then what the model does not do.

## Editing rules

### A value it has writes nothing

Every setter of an entity, a table record, the header and the
dictionaries compares first: given the value it has, it changes nothing, to the byte, and never throws, whatever the file
holds. A change writes the record it is about anew in the file's own style, or, for a vertex of a long polyline, the knots of a
spline or a loop of a hatch, the run of groups it is about, and every other record keeps its bytes.

### Appending

`AppendEntity` writes an entity made in code at the end of the ENTITIES section, or before the ENDBLK of a
block, with a handle above every handle of the file and every handle something points at, `$HANDSEED` set above it, the
block's BLOCK_RECORD as its owner from R13 on and group 67 in paper space, the blocks of its other layouts
(`*Paper_Space0` and on) among it. Its layer is added to the layer table where it is
not listed, in the colour 7 with CONTINUOUS, and the applications of its extended data to the table of applications. A file
of R12 takes no subclass markers and has no SPLINE, ELLIPSE, RAY, XLINE, LWPOLYLINE, HATCH, LEADER or MULTILEADER, nor
lineweights, true colours, or a linetype scale or visibility of an entity's own: those are refused, by `AppendEntity` and by
the setters alike, as an ELLIPSE is: "A ELLIPSE cannot be added to a DXF of version AC1009, which has no such type: R13
(AC1012) brought it." Nor has R12 an MTEXT, which is written there as one TEXT for each paragraph (`\P`, a column break `\N`
taken as one, blank paragraphs at its end left out): its words without their formatting, as `DxfMText.Text` reads them, its
height, turn and plane, the lines spaced as `LineSpaceDistance` says and held at the left, the middle or the right as the
MTEXT is held, in its text style where the drawing has it or is given it by name with the copy, else Standard. The TEXTs are
appended in its place and the MTEXT stays in no file: an MTEXT of two lines 2.5 high held at its top left at (10, 20) comes
out as two TEXTs on the baselines 17.5 and 13.33 high. A paragraph is not wrapped at the MTEXT's width, as AutoCAD's SAVEAS to
R12 wraps it by the letters of its font, which the library does not read.

### Walking while editing

A block is walked over the entities it holds when the walk begins, so that
`foreach (DxfEntity e in db.ModelSpace) e.Erase();` erases them all, as it does in AutoCAD: an entity erased on the way is
passed over, one appended on the way is not reached, and nothing throws.

### Erasing

`Erase()` takes an entity out with every record of it, a POLYLINE its vertices and end and an INSERT its
attributes, and its handle is not given again; when the file is saved, a GROUP no longer lists it, and one it leaves empty
goes, a list of reactors, a SORTENTSTABLE and a dictionary no longer hold it, the objects it owned go with it, and any other
pointer at it, as a table cell's at an erased attribute definition or an XRECORD's at an erased entity, stays where it stands,
the saving naming up to ten of them in the log (Warn) once, not again at each saving after. A table record and a block are
erased only where nothing uses them, as each says above.

What is tied to an erased entity lets it go then too, as AutoCAD 2021 leaves it after ERASE. Until the file is saved the ties
stand as they were, so that a program that follows the erasure itself finds them, and what it has untied by then is left as it
is:

| Tied to it | What the saving leaves | `UneraseObjects` |
|---|---|---|
| the association (`DxfDimAssoc`) of a dimension or leader | the points snapped to it go; with none left the association goes, and the extension dictionary it leaves empty. A linear dimension on two lines, one erased, keeps the point on the other; a perpendicular drawn from the end of a line goes with that line | ties it again |
| an associative hatch, on an outer boundary | the hatch follows nothing any more (`Associative` false), its loops as they were | ties it again |
| an associative hatch, on an island | that loop and the seed points go, and the hatch follows the others | |
| an associative array, on its path | the dependency goes out of the array's action, and the array stays | |
| an associative array, on what the action writes | the action goes out of its network | |
| a centre mark or centre line | the dependency stays, marked erased | takes the mark off |
| 2D constraints | the group is cut to what is left, as AutoCAD cuts it, in every space and block: the constraints of the entity go, with the geometry they alone held, and each length that went takes its variable and its constraint dimension (which is erased); a variable that read one gets its value in its place (`d2 = d1/2` shows `d2=25`), in a dimension on another plane too, and goes on reading the others (`d3 = d1+d2` without d1 is `50+d2`); the parameters of a dynamic block stay. A group left with no geometry goes. A group whose nodes are not read goes whole, a DWG counting it in `leftOut` and `Save(path, version)` saying so; one read from a DWG that kept it unread stays as it was in a DWG of the same version, where `AUDIT` finds 1 error | does not put the constraints back |
| 2D constraints, a constraint dimension erased | that length alone, with its variable | does not put it back |

`RemoveVertexAt` and `Reset` of a polyline cut the constraints of the segments that went in the same way, when the file is
saved. In a drawing older than R2010 the identifiers of the vertices of a polyline, by which constraints name them, move
with its vertices: `RemoveVertexAt(1)` of a polyline of identifiers 1, 2, 3, 4 leaves 1, 3, 4.

### Moving

`TransformBy` moves, turns, scales or mirrors an entity as AutoCAD's does: its record is written anew with the
new geometry, its look kept, and its extended data moved with it in the same writing, a POLYLINE that of its vertices and an
INSERT that of its attributes; one with none of the groups `XDataTransformBy` moves keeps the bytes of its extended data.
`GetTransformedCopy` moves a copy. Each class refuses what it cannot hold, with an `ArgumentException` and nothing written,
and an entity held in the system of its normal (a circle, an arc, a polyline of the plane, a text, an INSERT, a SOLID, a
hatch, a dimension) refuses a transformation that flattens that plane:

| Class | Takes | Refuses |
|---|---|---|
| [`DxfPolyline3d`](xref:GeometryHelper.Dxf.DxfPolyline3d), [`DxfSpline`](xref:GeometryHelper.Dxf.DxfSpline), [`DxfFace`](xref:GeometryHelper.Dxf.DxfFace), the meshes | any | nothing |
| [`DxfLine`](xref:GeometryHelper.Dxf.DxfLine), [`DxfDBPoint`](xref:GeometryHelper.Dxf.DxfDBPoint), [`DxfRay`](xref:GeometryHelper.Dxf.DxfRay), [`DxfXline`](xref:GeometryHelper.Dxf.DxfXline) | any; the turn of a point's symbol (group 50) is the angle the image of its x axis makes in the system of the new normal, from nought to a whole turn, as AutoCAD 2021 writes it: 180 across x = 40 and across z = 0, 150 for a symbol of 30 degrees across x = 40, 30 for a turn of 30 degrees, none where it is nought; a mirror leaves a normal of (0, 0, 1) as none where it takes it to (-0, 0, 1) | one that takes the normal of a line or a point, or the direction of a ray or an xline, to no length |
| [`DxfSolid`](xref:GeometryHelper.Dxf.DxfSolid) | any, its corners held in the system of its new normal, which a mirror takes as the image of the old one (across a plane that holds the normal it stays, across the plane of the SOLID it turns over, the corners where they were) | a flattening |
| [`DxfCircle`](xref:GeometryHelper.Dxf.DxfCircle), [`DxfArc`](xref:GeometryHelper.Dxf.DxfArc) | a scale alike in their plane, a turn, a mirror, whose new normal is the image of the old one as AutoCAD 2021 takes it, not the cross product of the images of the axes: a circle at (50, 50, 0) mirrored across x = 40 stands at (30, 50, 0) with the normal (0, 0, 1), and mirrored across z = 0 has the normal (0, 0, -1) and the centre where it was; an arc runs the other way round about it, 30 to 120 degrees across x = 40 being 60 to 150 | a scale more one way than the other, or a shear: a circle of radius 5 scaled by 2 along x would be an ellipse |
| [`DxfEllipse`](xref:GeometryHelper.Dxf.DxfEllipse) | any that leaves it an ellipse | a flattening |
| [`DxfPolyline`](xref:GeometryHelper.Dxf.DxfPolyline), [`DxfPolyline2d`](xref:GeometryHelper.Dxf.DxfPolyline2d) | any, where they have no arcs; with arcs, a scale alike in their plane; a mirror takes the image of the normal and changes the sign of every bulge, (60, 10), (80, 10) with a bulge of 0.5 across x = 40 being (20, 10), (0, 10) with -0.5 | with arcs, an uneven scale or a shear, which would make the arcs ellipses |
| [`DxfDBText`](xref:GeometryHelper.Dxf.DxfDBText), [`DxfAttributeReference`](xref:GeometryHelper.Dxf.DxfAttributeReference), [`DxfAttributeDefinition`](xref:GeometryHelper.Dxf.DxfAttributeDefinition) | any, a shear given to the text as its lean; a mirror keeps its words readable where the drawing's [`FontSearchPath`](xref:GeometryHelper.Dxf.DxfDatabase.FontSearchPath) measures them, as AutoCAD 2021's `TransformBy` does: the text is turned over in its plane first, across its upright where it reads along x, so that the mirror takes it to where the mirrored ink starts ("ABC" 3 high at (20, 40), its ink 8.445 wide, across x = 40 stands at (51.555, 40), across z = 0 at (28.445, 40) of the normal (0, 0, -1)), across its baseline for one that would read upside down. A text held by a second point (any justification) is turned over so with its first point worked out from the second and both carried: "ABC" centred on (30, 45) across x = 40 stands at (45.555, 45) held at (49.555, 45); one aligned or fitted on two points, or held by its right end, swaps its two points without asking for ink (aligned on (20, 40) and (40, 48) across x = 40 it runs from (60, 40) to (40, 48)), so it needs no font there; one held by its middle (72 of 4) is mirrored as it stands where it is turned across its upright. An annotative text turns each of its contexts over so, by the words at that context's height. Where no font measures the ink, the text is backwards or upside down, or of an odd justification (72 of 3, 4 or 5 with a vertical mode), a mirror turns its normal over as before | a flattening; an attribute of several lines, a shear |
| [`DxfMText`](xref:GeometryHelper.Dxf.DxfMText) | a turn, a mirror, a scale even or not, the columns with it; a mirror keeps the words readable, as AutoCAD 2021's `TransformBy` does (an MTEXT along x held by its top left, mirrored across x = 40, reads along x held by its top right, mirrored across y = 30 held by its bottom left; an annotative one holds its contexts so too, each held by the other side), the direction left of unit length by a scale and written (11) unless it is the world's x axis, whether the record had one or not, so that one turned 25 degrees about y reads along (0.906, 0, -0.423) with a direction written | a shear, which it cannot lean by, and a flattening |
| [`DxfBlockReference`](xref:GeometryHelper.Dxf.DxfBlockReference), [`DxfMInsertBlock`](xref:GeometryHelper.Dxf.DxfMInsertBlock) | a turn, a mirror and an uneven scale, taken into `ScaleFactors`; the attributes with it. A mirror turns the scale along x and keeps the one along y, the rotation from 0 to 360 degrees, as AutoCAD 2021's MIRROR and EXPLODE write it: (1, 1) mirrored about the y axis is (-1, 1) at 0 degrees, about the x axis (-1, 1) at 180. Out of an INSERT scaled unevenly, as (2, 1, 1), EXPLODE writes the inner INSERT's factors along x and y positive, the normal and the factor along z taking up the signs. EXPLODE out of a mirrored INSERT leaves the attributes of the INSERTs inside readable, under [`Mirrtext`](xref:GeometryHelper.Dxf.DxfDatabase.Mirrtext) mirrored | a shear, which its axes cannot hold, and a flattening |
| [`DxfHatch`](xref:GeometryHelper.Dxf.DxfHatch) | any: under an uneven scale or a shear its arcs become ellipse edges, as ezdxf makes them; seed points moved, the angle of a gradient kept, the scale of the pattern (41) kept by a mirror even where it scales (a mirror scaled by 2 leaves 2, a scaling alone makes 4); a mirror keeps the normal as the transformation takes it and reflects the loops (bulges change sign, arcs and circles run the other way round, ellipse axes are reflected), the seed points, but not the lines of the pattern, which stay as they were as AutoCAD's MIRRHATCH 0 leaves them (`TransformBy(transform, true)` reflects them, as MIRRHATCH 1 does); the direction of the pattern of an annotative hatch's context is carried by the transformation, but left as it was where the transformation takes the hatch's own system to the new one's straight (a hatch of normal (0, 1, 0) turned about z); the pattern angle turned by half a circle in the plane's system goes 180 or -180 as the sign of a nought in AutoCAD's sums comes (30 becomes 210 or -150, equal angles), which the library works out as AutoCAD 2021 does on 198 half turns of 14 normals | a flattening |
| [`DxfLeader`](xref:GeometryHelper.Dxf.DxfLeader) | any, its offsets with it; a mirror takes the image of the normal, as it does for a circle (a leader across x = 40 keeps (0, 0, 1), across z = 0 has (0, 0, -1)) | a flattening |
| [`DxfMLeader`](xref:GeometryHelper.Dxf.DxfMLeader) | a turn, a mirror, a scale alike | an uneven scale or a shear, as AutoCAD refuses it |
| the dimensions | any, the points moved as ezdxf's `transform()` moves them, the block with them where it is the dimension's alone and placed at no point of its own | a flattening |
| [`DxfTable`](xref:GeometryHelper.Dxf.DxfTable) | a move, a turn, a tilt, a mirror and a scale alike in every direction, its sizes scaled with it, the block with it where no other entity names it | a shear or a scale unlike along its axes, which would make its cells other than the rectangles AutoCAD lays it out in |
| [`DxfViewport`](xref:GeometryHelper.Dxf.DxfViewport) | a move and a scale alike, on its sheet, its view kept | a turn, a mirror or a stretch |
| [`DxfRasterImage`](xref:GeometryHelper.Dxf.DxfRasterImage), [`DxfWipeout`](xref:GeometryHelper.Dxf.DxfWipeout) | any, as AutoCAD 2021's `TransformBy` takes it: the corner moved, the pixel across and up turned and scaled, a shear leaning the sides and a mirror showing the image from behind; `GetTransformedCopy` of a wipeout refuses an uneven scale and a shear, as AutoCAD answers eCannotScaleNonUniformly | one that takes a side to no length, or the two onto one line |
| [`DxfOle2Frame`](xref:GeometryHelper.Dxf.DxfOle2Frame) | a move, a scale by one factor and a mirror about a line along x or y, the corners written into the head of its binary that AutoCAD reads; mirrored, the box of its corners, the picture not turned over, as AutoCAD 2021 mirrors one | a turn, a shear, a stretch or a move out of the plane xy, with `ArgumentException`: AutoCAD 2021 keeps a frame upright |
| a 3DSOLID, a BODY, a REGION, a SURFACE, a PLANESURFACE and a NURBSURFACE (`DxfUnknownEntity`) | a move, a turn, a mirror and a scale alike in every direction, as AutoCAD 2021 moves one, by the `transform` record of its ACIS data (see below) | a scale unlike along its axes or a shear, as AutoCAD answers eCannotScaleNonUniformly; a body with no ACIS data, or, but for a REGION of flat faces, data written before AutoCAD 2000 |
| an EXTRUDEDSURFACE, a REVOLVEDSURFACE, a LOFTEDSURFACE and a SWEPTSURFACE (`DxfUnknownEntity`) | as the row above; what the entity keeps of how it was made is moved with the body (see below) | as the row above; and one that keeps a curve it was made from as ACIS text, or of a kind the library does not read, with `NotSupportedException`, nothing written |
| any other [`DxfUnknownEntity`](xref:GeometryHelper.Dxf.DxfUnknownEntity) but an MLINE | nothing | everything, with `NotSupportedException`: its geometry is kept as the file has it |

A body of ACIS data is moved in SAT and SAB, in every version, from DXF and DWG: the transformation is composed into the
`transform` record of each of its bodies, one added where a body has none, and nothing else of the data is written anew, so
that a body moved a thousand times there and back holds one record and stands where it did to 1E-9. An extruded, revolved, lofted or swept surface
has its matrices (groups 40 to 47) composed with the transformation, the
sweep vector of an extrusion and the axis of a revolution carried (the axis turned over in a mirror, so that the same angle
sweeps the same side), and the curves it was made from (the bits under 310: profile, cross sections, guides and path, a
line, circle, arc, ellipse, spline, lightweight polyline, point or helix) written anew, as AutoCAD 2021 writes them, so
that the surface AutoCAD makes anew at a grip edit stands where its body does. The end tangents of a spline through fit
points keep their length where its knots are chords, and go by the root of the scale where they are roots of chords and
by the scale where they are even. Turned about a slanting axis, mirrored and
scaled by 2.5, the groups agree with AutoCAD's own to 1E-6. A REGION of flat faces
of lines and arcs is written anew, as before. A 3DSOLID that had a history (group 350) has none once moved, where AutoCAD
moves the history with it. The associations of an associative surface are left as they are, as AutoCAD leaves them when the
surface alone is moved, but that a scale takes with it the height of an extrusion, the distance of an offset and the radius
of a fillet, so that the next change of the curve gives the surface its scaled height (20 scaled by 2.5 stays 50); its matrices are composed with the transformation, where AutoCAD works out the path matrix of an
associative extrusion anew from its profile when it next makes it, and leaves the cross sections of an associative loft of
lines unmoved under a mirror. AutoCAD keeps the tie of a surface it moves, with its profile or without, and moves the
copy of the profile's edge that the association holds; the library keeps the tie and leaves that copy as it was. A surface
copied by itself has no tie, as AutoCAD's copy has none; copied with its profile, AutoCAD copies the association too and
the library does not.

A surface saved or copied into a drawing of another version has the curves it keeps written as that version writes them.
Only a spline differs: from R2013 it holds flags and a knot parameter more. An open cubic one through fit points by
square roots or even knots goes to R2010 as its control points and knots; a closed one has no form before R2013, and its
surface is left out by name.

AutoCAD 2021 scales the data of a body itself, where the library writes the scale into the `transform` record. A turn by
quarters or a mirror in a plane of the axes (their 45 degree planes among them) with a scale is written there as no
rotation, and AutoCAD boxes it as its own. A sweep along a closed ellipse or spline, a surface or a solid, that is turned
by any other angle and also scaled, or mirrored in any other plane and scaled, is drawn and measured right, but AutoCAD
gives it an empty box (`GeometricExtents` all 0). A solid swept along a helix or a spline of open ends can then have a box
too small: one along a helix of radius 40 and height 120, turned by 0.7 about (1, 2, 3) and scaled 2.5, is boxed 146 wide
in x where it is 313. Scaled alone, or turned or mirrored alone, it has its box. AutoCAD boxes the same solid right once its swept surface is
replaced by the spline surface that approximates it, as AutoCAD's own `ACISOUT` replaces it; the library keeps the swept
surface.

### Exploding

`Explode()` is every entity's, as AutoCAD's is, and gives new entities in no file, to be appended. Each class
breaks as AutoCAD breaks it:

| Class | Breaks into |
|---|---|
| `DxfBlockReference` | the entities of its block placed where it puts them, one level down: the block's ATTDEFs among them, each a `DxfAttributeDefinition` placed as the rest are, and none of the INSERT's ATTRIBs, whose values stay in its `AttributeCollection` |
| `DxfMInsertBlock` | refused with `NotSupportedException`, of one cell or more, as AutoCAD 2021's `Explode` refused one of a circle in 2 rows by 3 columns and one of one cell (eNotApplicable); `ExplodeToOwnerSpace` gives its first cell |
| `DxfPolyline`, `DxfPolyline2d` | a LINE for each straight segment and an ARC for each bulged one, in its order, each with its look and thickness, its widths left out as AutoCAD leaves them out, and a segment of no length too: a closed square of side 10 with one side bulged by 1 gives three lines and a half circle. Each LINE and ARC is on the polyline's normal, as AutoCAD gives it, so that their walls stand where its wall stood: a polyline on (0, 0, -1) at elevation 5 with a thickness of 2 gives walls from z = -5 down to -7. A POLYLINE fitted to a curve or a spline breaks along the vertices it is drawn through |
| `DxfPolyline3d` | a LINE for each segment between two vertices it is drawn through, the closing one among them: the polyline through (0, 0, 0), (1, 2, 3) and (4, 5, 6) gives two lines |
| `DxfMText` | a TEXT for each paragraph, as it is written into a drawing of R12 (see Appending): B-12 and M16 on two lines, 2.5 high, held at the top left at (10, 20), give two TEXTs on the baselines 17.5 and 13.33 high; a paragraph is not wrapped at its width, and a part of it in another font or height is not given a TEXT of its own, as AutoCAD gives it |
| the dimensions | the entities of the block they are drawn with (`*D7`), placed where the dimension draws them, as ezdxf's `virtual_entities()` places them, but the POINTs on Defpoints that mark where it measures, which AutoCAD 2021's `Explode()` leaves out: the picture AutoCAD drew last, so a point set since is not in it |
| `DxfTable` | the entities of its block (`*T12`), the lines of its cells and their words, placed where the table draws them: the picture AutoCAD drew last, so a cell's text set since is not in it |
| [`DxfPolyFaceMesh`](xref:GeometryHelper.Dxf.DxfPolyFaceMesh) | a 3DFACE for each face, in the order of the file, its corners the points its numbers name and the edge from a corner whose number is below nought hidden; a face of three corners ends on its third, and the edge from its third corner back to its first, the 3DFACE's fourth, is hidden with the third. A face record's own layer and colour are not the face's, as AutoCAD 2021's `Explode` gives a face of a record on a layer of its own, and of colour 1, the mesh's layer and BYLAYER. Its corners are its numbers up to the first of nought, as the reader takes them: a face of fewer than three corners so, (1, 2, 0, 4) among them, or one naming a point the mesh has not, is left out. A pyramid of a square base gives five faces |
| [`DxfPolygonMesh`](xref:GeometryHelper.Dxf.DxfPolygonMesh) | a 3DFACE for each cell of its grid, row after row, from its corner (m, n) to (m + 1, n), (m + 1, n + 1) and (m, n + 1), closed where the mesh is closed: a grid of 3 by 4 gives 6 faces, closed both ways 12. A smoothed mesh breaks as AutoCAD 2021's `Explode` breaks one: its points of flag 8, one more than `MSurfaceDensity` and `NSurfaceDensity` along an open direction, read as a grid of the densities themselves, row after row from the first, each cell from (m, n) to (m, n + 1), (m + 1, n + 1) and (m + 1, n): the 7 by 7 points of a mesh smoothed at 6 and 6 give 25 faces, the first of the points 0, 1, 7 and 6, as AutoCAD's do; where those points fill neither grid, it breaks into the cells of its frame |
| `DxfLeader` | as AutoCAD 2021's `Explode()` gives it: where it has an arrow, its arrowhead first, at the first vertex pointing away from the second, `Dimasz` times `Dimscale` long: an INSERT of its `Dimldrblk` block, or AutoCAD's closed filled arrow as a SOLID a third as wide as long, its corners the one on the right of the leader, the tip and the one on its left; then, straight, one LWPOLYLINE through its vertices (a LINE between each two where they stand off the plane of its normal, which a polyline cannot hold), or splined, one SPLINE through them, of degree 3, leaving along its first segment and reaching along its last, its knots the lengths of the chords, and its fit data the vertices it runs through and those two directions, as AutoCAD's has three fit points; the line starts at the arrow's back, but under `_ArchTick`, `_Oblique`, `_DotSmall`, `_Small`, `_Integral` and `_None` at the first vertex. A first segment shorter than two arrows has no arrow: with one 2.5 long, a segment of 5 has it and one of 4.9 none. Each in the leader's own look, its colour, true colour, linetype and lineweight, whatever DIMCLRD, DIMLTYPE and DIMLWD say. The leader from (0, 0, 0) through (10, 10, 0) to (20, 10, 0) with an arrow 2.5 long gives a SOLID and a polyline from (1.77, 1.77, 0); the vertex AutoCAD adds where the words of its annotation end is AutoCAD's to work out from its font and is not among them |
| `DxfMLeader` | as AutoCAD 2021's `Explode()` gives it: its words as an MTEXT (as wide as its record says, with its background mask: the fill, its colour, scale and transparency, or the drawing's background) or its block as an INSERT with its attributes, both in the multileader's own linetype and lineweight, then, leader by leader, its dogleg as a LINE from the last point of the leader, of no length where the dogleg has none, and line by line an LWPOLYLINE to the last point of the leader, or one SPLINE for a splined line, its knots the lengths of the chords, its fit data the points it runs through and its directions at the ends, then the arrowhead at the first vertex, where the first segment is more than twice as long as the arrow; each line starts at the back of its arrow, and the closed filled arrow is a SOLID a third as wide as long, its corners the one on the right, the tip and the one on the left. A multileader whose leader lines are splined has no dogleg drawn, and its splines run to the end the dogleg would have. A colour BYBLOCK is the multileader's own; the arrowheads have its own linetype, a SOLID its own lineweight and an INSERT of an arrow block its line's, turned by an angle from nought to a whole turn. The words on the right of two leader lines with a dogleg of 8 give an MTEXT, the dogleg, and a polyline and a SOLID for each line. The lines AutoCAD draws under or over the words, as long as the words are wide, are AutoCAD's to work out and are not among them. A copy in no file (`Clone()`) finds its blocks, linetype and text style in the drawing it was copied from and gives what its original gives, the values of its attributes among it; one whose block that drawing has erased since is refused with `InvalidOperationException`, the handle of the block said |
| an MLINE (`DxfUnknownEntity`) | from its record and its MLINESTYLE, for an open one its start caps, a LINE for each element along each segment, the miter lines at each joint where the style draws them, then its end caps: a line across the ends as two LINEs from the outer elements to the point halfway between them, an outer arc as one half circle, or two quarter ARCs where the outer elements' colours differ, and inner arcs joining each pair of inner elements (at the end both quarters have the colour of the element of the least offset, unless the scale is negative, as AutoCAD draws them). Each LINE has its element's colour and linetype. An element broken by MLEDIT gives a LINE for each piece left, one run on past the last vertex (a corner joint or a tee) a LINE from that vertex, and one that starts before the first vertex starts there, caps the MLINE leaves off are not drawn, and the fill is left out. Standard through four vertices gives six lines |
| a MESH (`DxfUnknownEntity`) not smoothed | a 3DFACE for each face, in the order of its list of faces, with the MESH's look and every edge drawn: a face of four corners a 3DFACE of them, a triangle one ending on its third corner, as ezdxf's `MeshBuilder` renders them; a cube 10 by 10 by 10 of eight vertices and six faces gives six 3DFACEs. A face of more than four corners breaks into a strip of triangles, as AutoCAD 2021 breaks one: from two corners on, the rest taken by turns from the far end and the near one, each triangle after the first the other way round, from its first two corners, or from its last two back the other way where it faces into a closed MESH, whose faces AutoCAD turns to face out: the corners 0 to 4 alone, or in an open MESH, give (0, 1, 4), (2, 4, 1) and (4, 2, 3), as the base of a pyramid facing up into it (4, 3, 0), (2, 0, 3) and (0, 2, 1); 0 to 5 alone (0, 1, 5), (2, 5, 1), (5, 2, 4) and (3, 4, 2), as such a base (5, 4, 0), (3, 0, 4), (0, 3, 1) and (2, 1, 3). A face of four corners or three that faces into a closed MESH is turned too, its corners read from its last back, as AutoCAD 2021 explodes one: the square base (0, 1, 2, 3) of a pyramid facing up into it gives the 3DFACE of (3, 2, 1, 0), a side (0, 3, 4) facing in (4, 3, 0); every other face is given as the file holds it. A face given a colour of its own keeps it on its 3DFACEs. A MESH smoothed (level 1 or more), and one that gives a face a material or a transparency of its own, or an edge or a vertex anything of its own, are refused with `NotSupportedException`, saying which |
| `DxfHatch` of a pattern | the dashes of each line of its pattern, as the HATCH holds them, cut by the loops its style fills by the even-odd rule, each a LINE, a dot a LINE of no length, laid from the base point of its line, as ezdxf's `hatch_entity` draws them; an arc, an ellipse and a polyline's bulge cut exactly, a spline within each sixteenth of a span of its knots. A dot that falls on a loop where its line crosses it is kept, and a line that runs along a straight edge gives nothing there, as AutoCAD 2021 gives nothing: DOTS 1.5875 apart in a square 30 by 20 from its corner give 228 dots, none on its bottom edge. In the outer style the loops flagged external or outermost are those it is cut by, as AutoCAD and ezdxf take them, ignoring islands those flagged external; where none is flagged, by how deep each lies. A square 30 by 20 of ANSI31 gives 11 lines; round a circle of radius 5 about its middle in the normal style, 14, the three lines that cross the circle broken in two. A pattern that would give more than 2 000 000 parts, or cross its loops more than 32 000 000 times (half a gigabyte of crossings), is refused before anything is made, and so is one whose loops lie more than 2^52 of its spacings or dash lengths from its base point |
| `DxfRasterImage`, `DxfWipeout` | a LINE along each side of `GetVertices()`, as AutoCAD 2021's `Explode` gives them, each with the image's look (AutoCAD's have none of their own): the frame of an image not clipped, four LINEs from the corner it is placed at up its left side and round, and the boundary of one clipped, three for a triangle; a side of no length left out |
| `DxfOle2Frame` | four LINEs along the edges of its frame, as AutoCAD 2021's `Explode` gives four, from the upper left corner round by the upper right, each with the frame's look; a side of no length left out, so that a frame of no corners gives none, where AutoCAD 2021 gives four of no length; the object itself is not kept |

The library explodes exactly these classes. Every other entity refuses with `NotSupportedException`: those AutoCAD does not
break, a LINE or a CIRCLE, as AutoCAD answers eNotApplicable for them, and some AutoCAD does break, listed under [What the
model does not do](#what-the-model-does-not-do), among them a HATCH filled solid or with a gradient, a MESH smoothed, and a
BODY and a surface, which AutoCAD breaks with its solid modeler, each refused with its reason; a REGION is exploded into the curves of its loops, and a 3DSOLID into a REGION and a SURFACE for each of its faces. A dimension or a table whose
drawing has no block of the name it is drawn by, and an MLINE whose drawing has no MLINESTYLE of its handle or name, throw
`InvalidOperationException`.

An MLINE of the block scaled alike stays an MLINE and a REGION a REGION, as AutoCAD keeps them; an MLINE scaled more one way
than another is placed as the lines and arcs it breaks into. A 3DSOLID, a BODY, a REGION and the seven surfaces are moved
with the rest and left out where the INSERT scales more one way than another, as AutoCAD 2021's EXPLODE leaves them out.
A HELIX, a MESH and a SHAPE of a block are left out, as the library cannot move them.

A TEXT or an ATTDEF of a block whose INSERT does not scale its three axes alike is shaped as AutoCAD 2021's EXPLODE shapes
it, which is not as `TransformBy` does: its height is that of its leaning upright across the new baseline, its width the new
baseline over that height, and its lean the new one (one past 85 degrees is not taken, and the old one stays). A text 10 high
leaning 15 degrees is 9.659 high, 2.071 wide and leans 28.19 degrees out of an INSERT scaled (2, 1, 1), and 19.319 high and
1.035 wide out of one scaled (2, 2, 1). A justified one has its second point carried and its first worked out from it. A
mirrored one keeps its normal, is written upside down (flag 4 of group 71 turned) and keeps its old lean. An MTEXT of plain
lines comes out as a TEXT for each line, placed the same way; one with codes of its own, or in columns, stays an MTEXT, its
letters not stretched as AutoCAD stretches the TEXTs it gives. Out of a mirrored INSERT scaled alike by other than 1, a
text turned over to be read and held centred, right or above its baseline has that point worked out by its words before the
scale, as AutoCAD works it out: words 28.72 wide, justified right, out of an INSERT scaled (-2, 2, 2) end 28.72 short of
where their mirror image ends. One aligned or fitted keeps its first point, its second as far from it as before the
scale, and its height or width factor is worked out from the two.

An INSERT inside the block that cannot hold the placing is exploded in its turn, a MINSERT in each of its cells (a circle in 3
columns by 2 rows turned 30 degrees, in a block inserted at twice its width, comes out as six ellipses, and AutoCAD 2021 refuses
to explode that insert at all); one of a block already being exploded further
out is refused with an `ArgumentException`; and what exploding an INSERT or a MINSERT makes is counted first and held to the
reader's 2 000 000 (`DxfReadOptions.MaxPlacedEntities`), past which an `InvalidOperationException` is thrown and nothing is
given: a block of 100 INSERTs turned by 20 degrees, of a block of 100 INSERTs turned by 10 degrees, of a block of 100 lines,
inserted at twice its width, explodes into 1 000 000 lines; with 200 lines it is refused before anything is made, in 0.8 s
the first time in a process and 0.26 s after. An INSERT
that comes out of it places the block of the drawing it came from, so that it explodes in its turn, with what that block now
holds. A HATCH, a LEADER, a MULTILEADER and an ACAD_TABLE of the block are placed as the rest are; a MULTILEADER or an
ACAD_TABLE under an INSERT that scales it unlike along its axes, or shears it, is left out, as it cannot hold that placing,
while one scaled alike or mirrored is kept.

`ExplodeToOwnerSpace()`, a member of `DxfBlockReference` as of AutoCAD's `BlockReference`, appends what `Explode()` gives to
the block the INSERT is in, in the order of the block, and keeps the INSERT with its ATTRIBs, as AutoCAD does:
`insert.ExplodeToOwnerSpace(); insert.Erase();` explodes it as AutoCAD's EXPLODE does, the attributes turned back into their
definitions. Where the drawing cannot hold a part, as R12 the ELLIPSE a circle comes out as under a scale unlike along its
axes, the parts appended before it are erased again. A MINSERT gives its first cell alone, as AutoCAD 2021's
`ExplodeToOwnerSpace` gave one circle of a MINSERT of a circle in 2 rows by 3 columns; its `GeometricExtents` is that
first cell's, and its `GeometryExtentsBestFit` is refused, as AutoCAD 2021's were, while the drawing's extents take in
every cell.

### Copying

`Clone()` copies any entity as it is, as AutoCAD's `Clone` does, a `DxfUnknownEntity` among them, an INSERT with
its attributes, and `GetTransformedCopy` copies and moves one; a copy is of the class of its original, a vertex a vertex, in
no file until it is appended. An erased entity refuses to be copied. A copy appended to the drawing it came from points at what
its original points at, and shares the block that draws it, a dimension's `*D`, a table's `*T`, an INSERT's `*U`. A copy of a
multileader keeps the attribute definitions its values are given for, and appended to another drawing gives each value to
the definition of the same tag in the block of the same name there, leaving it out where there is none; appended back to its
own drawing, it leaves out the value of a definition erased since, as ezdxf would otherwise find the definition missing. The
original keeps its handle of the erased definition, as AutoCAD leaves it.

Appended to another drawing, a copy's pointers are taken to the objects of the same name there, as AutoCAD's deep clone
between drawings maps them: a material (347), a plot style (390) or a visual style (348) by the names of its dictionary and its
entry, a record of a table by its name; a pointer to an object the drawing has no namesake of is left out, so that the
drawing's default holds, and a handle of extended data (1005) is kept in its place as null (0), as AutoCAD 2021's
`CopyObjects` keeps it, so that the groups after it keep theirs (`WblockCloneObjects` names the copy where what it names is
copied with it). The LINE of
the material Steel_mat at 2F copied into a drawing whose Steel_mat is 57 points at 57; into one with no Steel_mat it has no
material. A copy brings what it names that the drawing has not, and uses what the drawing has of the same name:

- the records of the tables, its layer, linetype, text style and dimension style, a dimension style's arrow blocks among
  them, by name, and the overrides of its dimension style (ACAD DSTYLE) naming the records of their names there;
- a block AutoCAD names itself it draws by, a dimension's `*D`, a table's `*T`, an INSERT's `*U`, under the first name of
  its letter the drawing has not (`*D2` beside a `*D1`), with every entity of it and any block of a name the drawing has not
  that it inserts;
- an INSERT's named block, under its name, with the blocks it inserts that the drawing has not and its description, units,
  explodability and scaling, as AutoCAD's `WblockCloneObjects` brings it; where the drawing has a block of the name, the
  copy places the drawing's own;
- every block it points to by a hard pointer so too, as AutoCAD's deep clone follows its pointers to them: a MULTILEADER's
  block and arrow blocks, the multileader of GKTAG copied alone into a drawing with no GKTAG bringing GKTAG and giving NUM 42
  to the copy of its attribute; and the block of an ACAD_TABLE's cell, which the table copied alone brings though its `*T`
  does not insert it.

A 3DSOLID, a REGION, a BODY and a surface keep their bodies however they are copied, alone or in a block that comes with
an INSERT: the SAB of R2013 and later, held in the section ACDSDATA under the entity's handle, goes to the copy's handle, and
into a drawing of another version the body is turned into that version's form as a save turns it; a body in text that
cannot be turned, but that the version reads, stays as it was. Some bodies cannot go to a version: a NURBS surface between
R2010 or before and R2013 or later, in either direction (CONVTONURBS's included), a lofted surface of R2007 or before into
R2013 or later, a body with no data into another version, and any body of another version into R12, R13 or R14. `Insert`,
`BindXref`, and the blocks that come with any copy, leave such a body out and copy the rest, as a save does: `CopyWarnings` of the drawing copied into says
"Left out of the copy, which AC1024 cannot hold as it is: NURBSURFACE 1.", or that they have no ACIS data. `Insert` by a
transformation leaves out a surface it cannot move so (any of the seven by one that scales more one way than another, and
an extruded, revolved, lofted or swept one that keeps a curve as ACIS text) and inserts the rest: "Left out of the copy,
which the library cannot move so: SWEPTSURFACE 2.". A body asked for
by itself, by `WblockCloneObjects`, or by `GetTransformedCopy` and `AppendEntity`, is refused with an `ArgumentException`
and nothing is written. An erased body's record is left out of the file saved, and `UneraseObjects` brings it back. A
surface a DWG holds whose ACIS data have no form in DXF is not among the drawing's entities, so it goes to no other
drawing; `CopyWarnings` says how many stay behind.

What the entities of a block copied point to among themselves, a LEADER to its MTEXT or a HATCH to its boundary, is kept
between their copies whichever comes first in the block, each listed among the reactors of what it points to, as AutoCAD
translates its map of ids once every object is copied. A MULTILEADER of a block copied places the copy of its block, and draws
its arrows by the copies of theirs, where those blocks are copied with it, though after it: a block W holding a multileader
of the block GKTAG and an INSERT of GKTAG, copied into another drawing, brings GKTAG, and W's multileader places that GKTAG
with the value of its attribute. So does every other pointer to a block copied after the entity that holds it, whichever
of the two comes first in the block: an ACAD_TABLE points to the copies of its `*T` (343) and of the blocks of its cells
(340), and a LEADER or a dimension whose style is overridden with an arrow block (DIMLDRBLK, DIMBLK, DIMBLK1, DIMBLK2) names
the copy of that block, by its handle, or by its name in a drawing of R12 (1070 5, 1000 BOLT). A copy of an INSERT places its block as the drawing it was copied from
has it now, edits and all, keeps to it when it is renamed there, and places nothing once it is erased.

`db.WblockCloneObjects(entities, owner)` copies entities of a drawing together into a block of another drawing, or of its
own, as AutoCAD's `WblockCloneObjects` copies the objects of ids, and gives the copies in the order of the entities: each
copied as `Clone()` and `AppendEntity` copy one, and what one of them points to among the others pointing to the copy of that
other. A HATCH copied with every object its loops follow follows their copies and stays associative; a LEADER copied with its
MTEXT, TOLERANCE or INSERT points to its copy, and a handle of extended data (1005) naming one of the others names its
copy: the LINE whose data names a CIRCLE, copied with it, names the CIRCLE's copy. A LEADER copied alone into another
drawing brings its annotation with it, which it points at by a hard pointer (340), as AutoCAD 2021's `WblockCloneObjects`
brings it; copied alone into its own drawing it points to nothing (`AnnoType` `NoAnnotation`), where `Clone()` and
`AppendEntity` keep its pointer. A HATCH copied without every object it follows follows none. No GROUP is copied, as
AutoCAD 2021's `WblockCloneObjects` and COPYCLIP copy none; `db.Insert` copies a drawing's groups with it, each all of
whose entities come into model space under its own name, or that name and `_1`, `_2` and on where the dictionary has it, an
anonymous one as the next `*A1`. Every copy is checked before any is added, so that a set the drawing cannot hold, a SPLINE for a drawing of
R12, changes nothing. A set whose blocks would come to insert themselves once written is refused whole too, with an
`ArgumentException`: a drawing whose block P holds an INSERT of M, a block it has not, as a drawing read from a file may,
refuses an INSERT of another drawing's M that inserts P, which would bring an M placing P and a P placing that M without
end. So are blocks of the other drawing that insert one another, and blocks brought that would come back to the block the
copies are added to; and a copy appended alone by `AppendEntity` is refused alike. A block AutoCAD names itself that a copy
brings takes no name an INSERT, a dimension or a table of this drawing gives of a block it has not, nor one an INSERT in a
block the set brings gives of a block neither drawing has: a DIMENSION here naming a `*D1` the drawing has not leaves the
copy of another's `*D1` to come as `*D2`, rather than drawing by it. An INSERT in a block brought that names a block its
drawing has not is copied as it is, naming it, and the set says how many there were, and their names, in one Debug line of
[`GeometryHelperLog`](xref:GeometryHelper.GeometryHelperLog); one such given among the entities is refused, as AutoCAD 2021's `WblockCloneObjects` refuses a set
holding or reaching one (`eWasErased`). A rectangle of four LINEs with a HATCH that follows them, copied together into another drawing, comes
out as four LINEs and a HATCH that follows those four, each LINE listing the HATCH among its reactors. A block AutoCAD
names itself that several of the entities draw by is copied once for the call, as AutoCAD's map of ids keeps one: two
INSERTs of one `*U1` copied together place one copy; copied by two calls, they place a copy each, as two calls of
AutoCAD's do.

A dynamic INSERT copied into another drawing of R2010 or later stays dynamic, as `db.Insert` keeps it: the dynamic block
it places comes with it, or the one its anonymous block stands for where it places a `*U`, which AutoCAD's deep clone brings
by the pointer of the INSERT's representation; then what makes them dynamic, as `db.Insert` copies it. An INSERT of
GH_PANEL set to a Width of 200, copied alone into a new drawing, brings `*U1` and GH_PANEL, reads Width 200 and is set again
as the one it was copied from. A drawing that has a block of the name keeps its own, as for any block: the copies stand for
it where it is dynamic, and are static otherwise; and a drawing older than R2000 takes a static copy of the
INSERT's block alone. Within `db.Insert` the drawing's blocks are merged first, so it brings nothing more. Copied one by one,
4 000 INSERTs of GH_PANEL of which 2 000 are set take about 0.6 seconds under .NET 10 and 1.1 under .NET Framework 4.8.

An associative array copied into another drawing, by `WblockCloneObjects`, `db.Insert` or `db.BindXref`, stays one, as
AutoCAD 2021's copies of it do: its action (ACDBASSOCACTION) comes with its body, parameters and dependencies, and the actions of items changed one by one, is listed
in the associative network of the block the INSERT is copied into (one is made where the block has none), and the INSERT
and the blocks of the array list the dependencies as reactors. A rectangular array of 3 rows by 4 columns so copied takes
5 columns in AutoCAD's `ARRAYEDIT`. A path array copied with its path follows the copy of the path; copied alone, it
keeps the curve it had in its parameter and stands as it did. A path array holds its items and its path in the drawing's
own coordinates, so one that `db.Insert` moves, turns or scales comes as if copied without its path: it is edited where it
is and no longer follows it, said in `CopyWarnings`; rectangular and polar arrays keep all under any of these. After
`WblockCloneObjects`, a path array and its path moved by `TransformBy` keep the tie when
`db.TransformAssociativeArrays` is called after it (below). A drawing of R12 takes plain INSERTs, and says so; so do the arrays copied from a
drawing read from a DWG that did not give their records, as one with associative surfaces. Copied into such a drawing, an
array stays an array: the network made for it and the one kept unread are one in the DWG saved. Within one drawing no
association is copied: a copy of an array's INSERT places the same block and is a plain INSERT.

`db.TransformAssociativeArrays(entities, transform)`, called once after `TransformBy`, keeps the arrays among the
entities as AutoCAD 2021's MOVE, ROTATE, SCALE, MIRROR and ALIGN keep them. An array never ends with a scaled INSERT:
its spacings, radius, start offset and source objects are scaled instead, so that a rectangular array with columns 15 apart scaled by
2 has columns 30 apart; an item replaced by another object moves with its place and keeps its size, and a spacing
given by an expression becomes a number. A path array transformed with its path stays tied to it, and one transformed
without it keeps the curve and no path. It returns the INSERTs it kept. An array scaled unevenly, one scaled while
another INSERT draws its blocks too, and one with a source object that cannot be scaled are not among them: they are drawn
as `TransformBy` left them, but their records are those of before, and AutoCAD puts the items back by them at the next
change of the array or its path. To undo the call, put back the records of before: the inverse transformation does not
bring back the tie to a path left behind.

The 2D constraints of entities copied together come with them by `db.CloneWithConstraints` (within a drawing too),
`db.Insert` and `db.BindXref`, as AutoCAD 2021's copies bring them. `WblockCloneObjects` leaves those of the entities
given behind, and brings those inside a block that comes with an INSERT. A group is cut to what was copied: a line stays
under a constraint only where what the constraint ties is copied, so two parallel lines copied alone come free, and a
line with a horizontal constraint and a length d1 keeps both. A constraint dimension comes with its geometry though it
is not among the entities given, and is left behind where its geometry is. Into a drawing whose group lies on the same
plane the group is extended, and a name already taken gets the next free number (d1 copied beside d1 and d2 becomes d3,
and d2 = d1/2 becomes d4 = d3/2), those of a network a DWG keeps unread among the names taken; the picture of the
dimension shows the new name. Within a drawing an expression goes on reading a variable that was not copied; in another
drawing its value takes its place, as AutoCAD writes it (d2 = d1*2-Wide becomes d1*2-7 where Wide is 7), a value below
nought in brackets, and an expression left with numbers alone becomes the value. `db.Insert` brings the user variables too, and takes those of the same name where the
drawing has them; scaled, it leaves out every dimensional constraint with its dimension, as AutoCAD does, and keeps the
variables.

Into a block of a drawing, as BLOCK makes one, `CloneWithConstraints` brings every variable the expressions read, and
those they read in turn, each under its own name and with its expression, as AutoCAD 2021 does: `d2 = d1*2 - wide`
of one line brings `d1`, though its line stays behind, and `wide`; a variable no expression reads is not brought. The
constraint dimensions in the block hold their values alone (`50.0100`, `R10.0000` in the picture of a radius), written
anew by the units of the drawing (`d1=50.00` goes in as `50` at `LUPREC` 2 with `DIMZIN` 8), and show name and
expression again (`d2=d1*2-wide`) when they are copied out of it; from one block into another they show what they
showed. Every dimension copied has a picture
of its own. A drawing that cannot hold them takes plain copies and says how many groups are left out (`CopyWarnings`), as does a drawing inserted with one axis scaled
more than another, whose groups cannot keep their shapes.

AutoCAD's WBLOCK command copies otherwise than its .NET `WblockCloneObjects`: every variable the expressions read
comes into the new drawing's model space with them, and the dimensions go on showing name and expression. Ask for that
by the fourth argument, `db.CloneWithConstraints(entities, other.ModelSpace, move, true, out var brought)`; for a block by
name give the block's entities. A line of length `d2 = d1*2 - wide` copied so from a drawing where `d1 = tall*4` and
`tall = wide*2` brings `d1`, `tall` and `wide`, and AutoCAD makes the line 150 long when `wide` is set from 7 to 10 in
the new drawing; without the argument it reads the values, `d2 = d1*2 - 7`. A variable the block copied into holds
already under the name and value of a user variable copied stands for it; one of another value comes under a name of its
own, as AutoCAD brings it: `wide = 7` into a drawing where `wide = 100` comes as `wide1`, and the lengths brought read
`wide1`. `Insert` of a whole drawing does the same.

`CloneWithConstraints` adds more to the block than it gives back: the constraint dimensions of the geometry copied, told in
`brought`. Copies that are to be moved take the transformation with them, for a group keeps the places of its geometry, a
fixed point among them:

```csharp
var move = GeoTransform3.Translation(new GeoVector3(900, 400, 0));
var copies = db.CloneWithConstraints(entities, db.ModelSpace, move, out var brought);

foreach (DxfEntity copy in copies.Concat(brought))
{
    copy.TransformBy(move);
}
```

Give the entities of one copy in one call. Each call into a drawing whose group lies on the same plane writes the whole
group again: 1 000 calls of two lines and two dimensions each took 72 s, the 4 000 entities they made 1.4 s in one call.

An entity erased since takes its whole group with it when the drawing is saved (see the table above), and drawings inserted
on one plane share a group.

What a copy by `Clone()` and `AppendEntity` leaves behind: a copy of an associative HATCH, in its own drawing or another,
leaves its boundary objects, each path counting the pointers it keeps (97 of 0 where it keeps none), and is no longer
associative (71 of 0), as AutoCAD's COPY leaves it; a LEADER appended to another drawing points to nothing (`AnnoType`
`NoAnnotation`), its annotation not coming with it; a copy of an ACAD_TABLE for another drawing keeps the values
its block cells give the attributes of a block that comes with it, each pointer (331) naming the copy of its attribute
definition, and loses those of a block the drawing has of its own, each pointer left out with its value (300) and the cell's
count (179) made to agree; a copy of the first column of an MTEXT of linked columns holds the words of them all and links to
none.

### Versions

An entity of a file of R12, or a copy of one (`GetTransformedCopy`, `GetOffsetCurves`, `GetSplitCurves`),
appended to a drawing of R13 or later is written in the forms AutoCAD writes there: its subclass markers in AutoCAD's order,
the marker AcDbEntity, its owner and a handle of its own. One of R13 or later appended to a drawing of R12 is written in the
forms of R12, as AutoCAD saves a drawing as R12: each record keeps the groups R12 has for its type, each read from the part of
the record it belongs to, so that the centred ATTRIB whose AcDbAttribute part writes 71 and 72 again keeps its justification,
and loses its markers, owner, lineweight, material and plot style, and an object embedded after its 101, as a multi-line
attribute's, which R12 reads as one line; an MTEXT is written as TEXTs, as Appending says. A DIMENSION is written in the forms
of R12 into a drawing of R12, its block with it, where every entity of the block has a form of R12, an MTEXT of the block
written as the TEXTs of its lines, so that a dimension of R2018 whose picture holds its text in an MTEXT goes into R12 with
its picture. A text style an entity copied between drawings of R12 and of R13 or later names is copied by name, as a layer is,
and the dimension style of a dimension, a leader or a tolerance copied into a drawing of R12 is written in the form of R12:
its name, flags and the variables R12 has, its texts (3, 4) and its arrow blocks by name (5, 6, 7) after its flags, a block
the drawing has not and a text it has none of written empty, as AutoCAD 2021 asks for all five ("Omitted group 5"), its text
style and the variables of later versions left out, said in the log. A dimension copied into a drawing before R2010 is
written without its version (280 of AcDbDimension), which R2010 brought and AutoCAD 2021 refuses in a DIMENSION of R2000
("Unexpected DXF group code: 280").
A HATCH copied into a drawing of another version is written as that version writes it, the count of fit points of a spline
edge as the version has it and a gradient dropped before R2004, as AutoCAD's SAVEAS drops it.

What a drawing of an older version has no room for is left out of what is copied into it, and said in the log at Debug
(saving keeps a dimension style override, as AutoCAD's SAVEAS to R2000-R2007 keeps it; only copying leaves it out): an override of a dimension style (ACAD DSTYLE) of a variable the version has not,
as DIMLTYPE and DIMFXLEN of R2007 on a dimension copied or made in code for a drawing of R2000, or DIMDEC of R2000 for one of
R12; and a group of a dimension style or a layer copied by name with an entity that the version has not, as a DIMSTYLE's
DIMFXLEN (49), DIMJOGANG (50), DIMTFILL (69), DIMTFILLCLR (its second 70), DIMFXLENON (290), linetypes (345 to 347) and
DIMTXTDIRECTION (294), and a LAYER's true colour and colour book (420, 430) of R2004 and material (347, 348) of R2007, in a
drawing of R2000; a LAYER's plotting, lineweight and plot style (290, 370, 390) of R2000 go too in a drawing of R13 or R14,
the versions taken as ezdxf gives them. In a drawing of R12 an override of an arrow block
(DIMBLK, DIMBLK1, DIMBLK2) names the block by its name, as R12 writes it, where the drawing has a block of the name, and is left
out, said in the log, where it has none. A record set on a dimension in no drawing for a variable the version has not is
refused.

### Memory

A copy in no file, and an entity made in code, holds its own records alone: one file holds every copy of a
drawing and keeps none of them, about 460 bytes a copy, so that the explode of an INSERT of 1 000 000 lines holds 440 MB.

## What the model does not do

- It draws nothing anew. The block that draws a dimension (`*D`) or a table (`*T`) is left as it was when a point, a text, a
  cell or a variable of its style changes, for AutoCAD to draw anew; until AutoCAD does, it shows the old picture. AutoCAD 2021 draws a
  dimension's block anew only when it is edited, not on opening or REGEN; a table's it draws anew on opening. A dimension's
  `Measurement` is worked out from its points all the same.
- Without `FontSearchPath` (see Fonts) it has no fonts. A text's `GeometricExtents` is the point it stands at; an MTEXT's `ActualWidth` and `ActualHeight` are what
  the file says, nought where it says nothing; where the words of an MTEXT wrap, and the box of a fitted or aligned TEXT, are
  AutoCAD's to work out, and so is where it wraps an MTEXT exploded or written into R12 as TEXTs.
- Without `PatternSearchPath` (see Hatches) it has no pattern file, and carries none of AutoCAD's. A pattern of AutoCAD's
  acad.pat the HATCH does not hold the lines of, ANSI31 given by `SetHatchPattern` among them, holds no lines
  (`NumberOfPatternDefinitions` 0), its name written for AutoCAD to take the lines from its own file, and `Explode()` and
  `GetHatchLinesData()` refuse it. AutoCAD 2021 draws none of those lines either, even after REGEN, until the hatch is
  edited: give the drawing the folder of the pattern files, or a pattern of the user's own (`_USER`), where the lines must
  show. A leader drawn anew (`EvaluateLeader`),
  where a multileader's leaders meet its words are not worked out (the size of those words in its `GeometricExtents` is, where
  the fonts measure them): a
  leader added on the left of words held at their top left is landed as AutoCAD lands it, but one on their right, which
  AutoCAD lands as far right as its font makes the words wide, starts its dogleg at the base point of the content (10 of
  the context data), as does one of a block, at the origin where the block is placed after its leader line is added; and
  a gap, dogleg, height or scale set afterwards leaves the words where they are, where AutoCAD moves them to keep the
  landing.
- It evaluates only the dynamic blocks it can write. `DynamicBlockReferencePropertyCollection` reads the values AutoCAD
  saved of every parameter; the constraint parameters give their distances and angles, set by solving the block's
  constraints (check D27).
  - Written and set: linear parameters with stretch, move, scale and array actions; XY parameters with stretch, move and
    array actions; polar parameters with polar stretch, stretch and move actions; point parameters with move actions;
    rotation parameters with rotate actions; flip parameters with flip actions; one visibility parameter; lookup parameters
    with their tables, of the distances of linear, XY and polar parameters, the x and y of point parameters and the angles
    of polar and rotation parameters; one block properties table of those columns and of attribute definitions, set by
    its row, its user parameters set where AutoCAD wrote them;
    and one alignment and one base point parameter, which give no property. Linear, XY, polar and rotation parameters take
    value sets. A stretch holds lines, polylines, leaders, old 2D polylines of straight segments and wipeouts by their
    points, arcs by both ends or, lying flat, by one, and circles, texts, multiline texts, INSERTs, ellipses and hatches
    whole, in a frame of a rectangle; a stretch and a move take a distance multiplier and an angle offset. A polar stretch
    holds lines, polylines, arcs by both ends, circles, texts, multiline texts and INSERTs so, and turns other entities only. A
    stretch, a move, a scale and a rotate take attribute definitions locked in their block, the INSERTs' ATTRIBs following
    (check D30), and so does a polar stretch, to stretch or to turn only: AutoCAD 2021 turned and moved such an ATTDEF
    and its ATTRIB, and turned one it turned only, as the library does within 3E-13, on INSERTs plain, turned a quarter at
    the scale 2 and mirrored, and left one not locked where it was (check D34).
  - A flip stands beside the other parameters and actions. It is written holding each action all of whose entities it
    mirrors, and that action's parameter where it mirrors all the parameter's actions work on: AutoCAD 2021 then works the
    action first and flips what it made (check df1). It may also mirror a part of what an action works on where the two
    give one result in either order: a move or a stretch along the reflection line, a scale about a point on it, another
    flip about the same line or one at a right angle.
  - Refused when written, with `NotSupportedException`, as AutoCAD 2021 worked them out from where an INSERT's last set left
    it rather than from its values: a flip of a part of what an action works on where the order tells (a move or a
    stretch across the line, a rotate, an array, a polar stretch), an arc a stretch holds by one end and a flip mirrors
    (the mirror swaps its ends), two flips of one entity about lines at any other angle, and a rotate or a scale of an
    entity a stretch or a move holds (check v21). An entity both copied by an array, or turned by a polar stretch, and
    worked on by another action is refused too, an order no sample of AutoCAD shows, but for an entity a stretch of another
    parameter holds, which the array then copies as stretched (check df4). In a block of another writer a move may take
    what a polar stretch holds: its distance is set, its angle only while the move's parameter keeps the block's own value.
  - Not written: a frame of a polygon; a text aligned or fitted between two points and an INSERT of rows and columns in a
    stretch; an attribute definition not locked in its block in any action, or in an array (AutoCAD 2021 refused
    to set an INSERT of an array holding one, eInvalidInput, check D34), or in a flip about a line not square to its
    baseline, or one whose words the drawing's fonts do not measure; an arc held by one end in a polar stretch; a polar stretch of a distance multiplier or
    an angle offset, or tied to the base grip; a stretch or a move tied to a base grip and a move carrying other
    parameters, which are set where AutoCAD's Block Editor wrote them; a
    symmetric constraint, a value set of an angular constraint parameter, and a block properties table of a
    column of a lookup parameter, or of empty cells of a parameter.
  - Set where another writer wrote them: stretches and moves tied to a parameter's base grip and moves carrying other
    linear parameters; a stretch that holds points of other parameters: both points of a linear or a flip parameter, which
    go along with it, the end point of one or the base point of one, which change its distance, the base point of the block,
    which takes the INSERT along, and the position of a point parameter, so eight linear parameters tied to one stretch
    read one value (check df4b); a stretch that lists an entity and names no point of it, which moves whole; a move that
    lists actions, the grips of parameters it does not carry, and a parameter an array follows (check dyn2); a move carrying the base point parameter and all
    else the block holds, which moves the INSERT by the change and leaves the block as it was (a Base Point move of -3
    on an INSERT at (30, 40) puts it at (27, 40)); a linear parameter measured from its middle, a Size of 20 set to 30
    moving each end by 5, whose grips the library does not move (its moves, stretches, arrays and scales are set: an array
    of a distance of 100 set to 140 starts 20 further back, and a scale whose base point is not independent scales what is
    drawn about where the base point goes, so a line at (50, 28) at 140 set to 60 stands at (32.857, 12), as AutoCAD 2021
    drew it); a polar parameter measured from its middle, set as one measured from its start, whose grips the library does not move
    either; a move carrying the scale or rotate of an independent
    base point, the point going with it (check df4b); attribute definitions not locked in their block, which a move, a scale and a rotate leave where they
    are and a stretch moves without their ATTRIBs, as AutoCAD 2021 did (check D30); a polar stretch naming an entity to
    turn only in its selection too, or its parameter's grip; constraint parameters, by
    solving the block's constraints, and a flip carrying them (check D27). The network is copied into the anonymous block
    at the values set, from which AutoCAD 2021 set such an INSERT again as from its own (check D27b).
  - Not set, with `NotSupportedException`, nothing written: an INSERT of a block of another writer holding what is not
    written above or refused (a constraint other than those of
    AutoCAD's samples, geometry other than lines, arcs, circles, polyline edges and construction lines flat in the block,
    an expression of another function, or a value the constraints cannot meet; a line or an arc they do not tell the fate of, geometry changed since it was
    constrained, or an action that moves some of what a constraint ties; a polar stretch tied to the base grip or of a multiplier or an offset, a move
    carrying a parameter other than a linear one, a flip, a point or the base point, or one that chains its actions, a
    move carrying the base point that leaves an entity or a parameter of the block, a stretch holding one point of a
    parameter that has actions of its own unless it chains them, is tied to the others by the stretch, or is a point whose
    moves move the INSERT, a move or a stretch that takes the reflection line of a flip along while the flip is on, or did
    so in the INSERT's history until the INSERT is reset, any other action holding a parameter that gives something to work out,
    an attribute definition in an array, or in a flip as above, a lookup column of another kind than those written above, as
    a visibility state's, a block properties table column of another kind, or a lookup of a block whose table its properties must match), and an INSERT
    that keeps the base point of a linear, an XY, a polar, a rotation or a flip parameter away from the block's own, as
    the moves carrying it leave it, as a grip moved that of AutoCAD's XY sample, which AutoCAD draws from there.

  A linear, XY, polar, point, rotation or flip parameter no action follows, not even a lookup's, reads read only, and so
  does the `Origin` of a linear, an XY or a polar parameter with no grip at its base point. AutoCAD 2021's Properties
  palette refuses them; its .NET setter sets them, and so does the library (check df4b).

  A block whose entities another program changed keeps the values AutoCAD saved. `ConvertToStaticBlock` copies what the
  INSERT draws as it stands; `ResetBlock` puts its values back to the block's own. `db.Insert` of another drawing and `WblockCloneObjects` keep a
  dynamic block dynamic, as AutoCAD's own insert does, in a drawing of R2000 or later.
- It resolves no external reference: `AttachXref` writes the block that names the drawing, and reading that drawing into it
  is AutoCAD's work when it opens this one, so an INSERT of it places nothing here and `XrefStatus` is never `Unloaded`.
- It does not explode every entity AutoCAD explodes. `Explode()` refuses with `NotSupportedException` a HATCH filled solid
  or with a gradient, whose parts AutoCAD's EXPLODE makes and the library does not work out; a MESH smoothed, which AutoCAD
  breaks into the 3DFACEs of the faces its smoothing makes, and one whose faces have a material or a transparency of their
  own; a BODY and a surface, which AutoCAD breaks with its solid modeler (ACIS), a 3DSOLID with a face the library does not read, and a REGION whose body is not flat faces of lines and arcs of ellipses;
  and every other type the library keeps as a `DxfUnknownEntity` but the MLINE and the MESH. It gives a dimension's and a
  table's parts as their last picture, not as their data now, and AutoCAD 2021 draws a table anew before it explodes it;
  and it leaves out the vertex AutoCAD adds to an exploded leader where the words of its annotation end, and the lines
  under or over a multileader's words, whose length the width of the words decides.
- It makes no drawing from nothing but [`DxfWriter`](xref:GeometryHelper.Dxf.DxfWriter)'s, of R2000 or of a later version named (`new DxfDatabase("AC1024")`),
  reads no DWG and no binary DXF, and saves a drawing in its own version only.
- It has none of AutoCAD's members that need AutoCAD running: `ObjectId`, transactions, documents, drawing to the screen
  (`Draw`, `Highlight`), grips and object snaps, overrules, events and undo.

What is still to be checked in AutoCAD itself is listed in [Checking against AutoCAD](../dxf-autocad-checks.md), and a whole
session of editing, run against the library, is in [Editing a drawing, step by step](../dxf-editing-example.md).

## See also

- [Entities and curves](entities.md).
- [The DXF checks against AutoCAD](../dxf-autocad-checks.md).
