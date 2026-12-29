using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // Copying entities of the drawing together, as AutoCAD's Database.WblockCloneObjects copies the objects of ids.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Copies entities of this drawing into a block of another drawing, or of this one, together, as AutoCAD's
        /// <c>WblockCloneObjects</c> copies the objects of ids: each as <see cref="DxfEntity.Clone"/> copies it, added to the
        /// block as <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> adds one, with what it brings (its layer, linetype,
        /// text and dimension styles, the blocks it is drawn by); and what one of them points to among the others pointing to the
        /// copy of that other, as AutoCAD's map of ids keeps it across the objects copied together.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A HATCH copied with every object its loops follow follows their copies, and is associative, as the HATCH is; with
        /// some of them left behind it follows none, as a HATCH copied alone. A MULTILEADER of a block copied with an INSERT places
        /// the copy of its block and draws its arrows by the copies of theirs, where those blocks come along, as a block W holding
        /// a multileader of the block GKTAG and an INSERT of GKTAG brings GKTAG; so too an ACAD_TABLE points to the copies of its
        /// picture and of the blocks of its cells, and a LEADER or a dimension whose dimension style is overridden with an arrow
        /// block (DIMLDRBLK, DIMBLK, DIMBLK1, DIMBLK2) names the copy of that block, whichever of the two is copied first: a
        /// block W holding the leader with DIMLDRBLK GKTAG brings GKTAG after W, and the copy of the leader names it. A LEADER copied with the MTEXT, TOLERANCE or INSERT
        /// it points to points to its copy; copied alone into another drawing, it brings that annotation with it, which it points
        /// at by a hard pointer (340), as AutoCAD 2021's WblockCloneObjects brought the MTEXT of a leader copied alone, the copy
        /// of the annotation not among those given back; copied alone within this drawing, it points to none
        /// (<see cref="DxfLeader.AnnoType"/> <see cref="DxfAnnotationType.NoAnnotation"/>). A handle of extended data (1005)
        /// naming an entity copied with it names that entity's copy; one naming anything else is null (0) in a copy into
        /// another drawing, in its place, as AutoCAD keeps it. The field of a text's words (<see cref="DxfDBObject.GetField()"/>),
        /// and of each attribute of an INSERT copied, is copied with it and listed in the drawing's list of fields. No GROUP is copied, as AutoCAD 2021's WblockCloneObjects copies
        /// none: <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/> copies them.
        /// </para>
        /// <para>
        /// Every copy is checked to be one the block's drawing can hold before any is added, so that a copy refused changes
        /// nothing: a SPLINE into a drawing of R12 refuses the whole set, and so does a block the copies bring that would insert
        /// itself once written, by its own INSERTs or theirs, through the blocks of the drawing copied into: that drawing's P
        /// holding an INSERT of M, a block it has not (as a drawing read from a file may), and this drawing's M an INSERT of P,
        /// an INSERT of M copied would bring an M that places P, which places that M, without end. A set whose INSERTs would
        /// bring blocks that come back to the block they are added to is refused too. A block AutoCAD names itself that one
        /// entity of the set brings takes no name an INSERT in a block another brings gives of a block neither drawing has, as
        /// a block one entity brings takes none of its own: this drawing having *U1 and *U2, and the other's Q an INSERT of
        /// *U3, which it has not, an INSERT of its *U1 copied with one of Q brings *U1 as *U4, and Q's INSERT of *U3 places
        /// nothing, as where it came from. INSERTs of blocks their drawing has not, in the blocks the set brings, are copied as
        /// they are and said in one Debug line for the set. An MTEXT added to a drawing of R12 is written as TEXTs,
        /// as <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> writes it, and its place in the list given back is the
        /// MTEXT itself, in no file. A block AutoCAD names itself that several of the entities draw by is copied once for the
        /// call, as AutoCAD's map of ids keeps one: two INSERTs of one *U1 copied together place one copy, and copied by two
        /// calls a copy each.
        /// </para>
        /// <para>
        /// A dynamic INSERT copied into another drawing of R2010 (AC1024) or later stays dynamic, as
        /// <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/> keeps it: the dynamic block it places
        /// comes with it, or the one its anonymous block stands for where it places a *U, as AutoCAD's deep clone brings it by
        /// the pointer of the INSERT's representation, and then what makes them dynamic, as that <c>Insert</c> copies it. An
        /// INSERT of GH_PANEL set to a Width of 200, copied alone into a new drawing, brings *U1 and GH_PANEL, reads Width 200
        /// and is set again as the one it was copied from. A block of the name the drawing has is its own: the copies stand for
        /// it where it is dynamic, and are static otherwise; a drawing older than R2000 takes a static copy of the INSERT's block
        /// alone, as before.
        /// </para>
        /// <para>
        /// A viewport clipped by an entity (<see cref="DxfViewport.NonRectClipEntity"/>) copied together with that entity names its
        /// copy (group 340), which lists the copy as its only reactor; copied alone into another drawing it brings the entity,
        /// appended after it and not among those given back, and copied alone within this drawing it keeps naming its original's
        /// entity, which does not list it, as AutoCAD 2021's <c>WblockCloneObjects</c> and <c>DeepCloneObjects</c> leave them.
        /// </para>
        /// <para>
        /// A framed MTEXT of a drawing older than R2018 names in its extended data a border polyline kept beside it; brought
        /// into a drawing of R2018, which keeps the frame in the text alone, that polyline is not brought. Its place in the
        /// list given back holds a copy that is in no block (<see cref="DxfDBObject.OwnerHandle"/> null, not erased), so that
        /// the list keeps its length and order. A polyline copied without its MTEXT, or one the MTEXT does not name, is
        /// brought as any other.
        /// </para>
        /// <para>
        /// An associative array copied into another drawing comes with its association, listed in the network of the block its
        /// INSERT is copied into, as AutoCAD 2021 keeps it; a path array copied without its path keeps its items. Within one
        /// drawing the copy is a plain INSERT.
        /// </para>
        /// <para>
        /// A rectangle of four LINEs with a HATCH that follows them, copied together into another drawing, comes out as four
        /// LINEs and a HATCH that follows those four, each LINE listing the HATCH among its reactors.
        /// </para>
        /// <para>
        /// The extension dictionary of an entity is copied with it, as AutoCAD's deep clone copies the objects an entity owns: an
        /// INSERT clipped by <see cref="DxfBlockReference.ClipTo"/> (a SPATIAL filter under ACAD_FILTER) comes out clipped, with a
        /// filter of its own, and a record of an application (an XRECORD) comes with it; so too for the INSERTs of a drawing
        /// <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/> inserts or <see cref="BindXref(DxfBlockTableRecord, DxfDatabase, bool)"/> binds. The
        /// entries copied by other means (fields, annotation contexts, what stands for a dynamic block) are copied once.
        /// </para>
        /// <para>
        /// The association of a dimension (ACAD_DIMASSOC) is not copied as an object but made anew, as AutoCAD's deep clone keeps
        /// a dimension tied to what is copied with it (measured in AutoCAD 2021 for -XREF Bind with BINDTYPE 0 and 1, BLOCK, an
        /// INSERT of a drawing, an exploded INSERT and WBLOCK): the copy of a DIMLINEAR tied to both ends of a LINE, copied with
        /// that LINE, is tied to both ends of the LINE's copy, each of the two listing the new DIMASSOC among its reactors, and
        /// the original stays as it was. An object the dimension was tied to that is not copied with it stays the one the copy
        /// is tied to where the copy goes into a block of this drawing (BLOCK of a dimension and the first of two lines: the
        /// first point on the copy of that line, the second still on the second line, which lists the new DIMASSOC too; BLOCK
        /// of the dimension alone ties it to the lines it was tied to), and is left out where it goes into a space, as COPY,
        /// MIRROR and ARRAY leave it (COPY of the dimension alone: tied to nothing; with one of its two lines: one point
        /// tied, to that line's copy), and in another drawing (WBLOCK of the same two: one point tied, to the copy of the
        /// first line; the dimension alone: tied to nothing). A point
        /// tied into a block, or into an external reference, is kept where the INSERT on the way there is copied, to the same
        /// object of the block within a drawing and to its copy in another, and left out where the INSERT is not copied or the
        /// drawing copied into has a block of the name already, whose objects are not the ones named. This holds for the entities given and not for those
        /// of the anonymous blocks they bring. <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/>
        /// moves the points the DIMASSOC keeps with the copies it moves.
        /// </para>
        /// <para>
        /// A 3DSOLID, REGION, BODY or surface takes its ACIS data with it, turned into the form of the drawing copied into. One
        /// given by itself that cannot be turned is refused; one in a block brought along is left out and said
        /// (<see cref="CopyWarnings"/> of the drawing copied into).
        /// </para>
        /// <para>
        /// The 2D constraints of the entities given stay behind, and a constraint dimension given is copied as a plain one:
        /// <see cref="CloneWithConstraints(IEnumerable{DxfEntity}, DxfBlockTableRecord, GeoTransform3, out IReadOnlyList{DxfEntity})"/> brings them, and is told where the copies are to go. The constraints in the blocks
        /// the copies bring come with their blocks by either.
        /// </para>
        /// </remarks>
        /// <param name="source">The entities, of this drawing and not erased, each once.</param>
        /// <param name="owner">The block of model space, paper space or a block of a drawing the copies are added to.</param>
        /// <returns>The copies, in the order of the entities given.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entities or the block are null.</exception>
        /// <exception cref="ArgumentException">Thrown when an entity is null, given twice, erased, of another drawing, or a record
        /// that follows another (a VERTEX or an ATTRIB); or when the block's drawing cannot hold a copy, as
        /// <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/> says; or when a block the copies bring would insert itself,
        /// or make the block insert itself, at any depth, which AutoCAD's AUDIT takes out. Nothing is added then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is in no drawing.</exception>
        public IReadOnlyList<DxfEntity> WblockCloneObjects(IEnumerable<DxfEntity> source, DxfBlockTableRecord owner) =>
            CopyCounted(source, owner, false, out _);

        /// <summary>
        /// Copies entities together as <see cref="WblockCloneObjects(IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> does,
        /// telling how far it has got and giving it up when a token says so.
        /// </summary>
        /// <remarks>
        /// The token is looked at while the copies are made and checked, before anything is written: stopped then, the drawing
        /// copied into saves byte for byte as before the call, and the stop is heard within a thousand entities. That is about
        /// the first 0.4 of the work: of 100 000 lines into a new drawing 0.6 s of 1.4 s. Once the copies are being written it
        /// is not looked at again, and the call runs to its end.
        /// </remarks>
        /// <param name="source">The entities, of this drawing and not erased, each once.</param>
        /// <param name="owner">The block of model space, paper space or a block of a drawing the copies are added to.</param>
        /// <param name="progress">Told how far the copy has got, a share from 0 to 1 in thousandths, never going back, and 1
        /// once it has ended, on the thread of the call; null tells no one. It may read the drawings but must not change them.
        /// What it throws comes out of the call: before anything is written the copy gives up, after it the copy ends first.</param>
        /// <param name="stop">What stops the copy.</param>
        /// <returns>The copies, in the order of the entities given.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entities or the block are null.</exception>
        /// <exception cref="ArgumentException">Thrown as by the overload without a token; nothing is added then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is in no drawing.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was written.</exception>
        public IReadOnlyList<DxfEntity> WblockCloneObjects(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            IProgress<double> progress,
            CancellationToken stop
        )
        {
            IReadOnlyList<DxfEntity> made = null;
            Stoppable(progress, stop, steps => made = CopyCounted(source, owner, false, out _, steps));
            return made;
        }

        // Runs a long copy with the steps of a progress and a token, and says what the progress threw on the way out.
        private static void Stoppable(IProgress<double> progress, CancellationToken stop, Action<ProgressSteps> copy)
        {
            stop.ThrowIfCancellationRequested();
            ProgressSteps steps = ProgressSteps.Of(progress, stop);

            try
            {
                copy(steps);
                steps?.Done();
                steps?.Rethrow();
            }
            catch (OperationCanceledException)
            {
                steps?.Rethrow();
                throw;
            }
        }

        /// <summary>
        /// Copies entities together as <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> does, with their 2D constraints, as AutoCAD 2021's
        /// <c>WblockCloneObjects</c> and <c>DeepCloneObjects</c> bring them: a group cut to what was copied, the variables of
        /// its dimensions under free names, and the constraint dimensions of the geometry copied. What joined the block without
        /// being given is told (<paramref name="brought"/>), for the caller to move, list or erase with the copies.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A line under a horizontal constraint and a length d1, given alone and copied beside itself, gains both: the length is
        /// named d2, and its dimension is the one entity brought. A constraint dimension given without the geometry it measures
        /// is not copied, as in AutoCAD: its place in the list given back holds a copy that is in no drawing (its handle is
        /// null).
        /// </para>
        /// <para>
        /// Into a block of a drawing, as BLOCK makes one, every variable the expressions read comes too, and those they read
        /// in turn, under their own names and with their expressions (<c>d2 = d1*2 - wide</c> of one line brings d1, though
        /// its line stays behind), and the constraint dimensions hold their values alone; out of a block they show name and
        /// expression again.
        /// </para>
        /// <para>
        /// A group of constraints keeps the places of its geometry, a fixed point among them. Where the copies are to be
        /// moved, give the transformation (<paramref name="move"/>) and then move the copies and what was brought by it: the
        /// group is put where they will be. Moved without it, a line fixed at (100, 125) and pasted at (1000, 525) is drawn
        /// back to (100, 125) by the first edit that solves the constraints. One that scales leaves every dimensional
        /// constraint and its dimension out, as an <c>Insert</c> scaled does.
        /// </para>
        /// </remarks>
        /// <param name="source">The entities, of this drawing and not erased, each once.</param>
        /// <param name="owner">The block of model space, paper space or a block of a drawing the copies are added to.</param>
        /// <param name="move">What the caller moves the copies by afterwards; null where they stay.</param>
        /// <param name="brought">The entities added to the block beside the copies given back: constraint dimensions, the
        /// annotation of a LEADER, the boundary of a clipped viewport; empty for none. They are not moved.</param>
        /// <returns>The copies, in the order of the entities given.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entities or the block are null.</exception>
        /// <exception cref="ArgumentException">Thrown as by <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/>; nothing is added then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is in no drawing.</exception>
        public IReadOnlyList<DxfEntity> CloneWithConstraints(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            GeoTransform3 move,
            out IReadOnlyList<DxfEntity> brought
        ) => CopyWithConstraints(source, owner, move, out brought, null);

        // CloneWithConstraints, with the steps of a long copy where there are some.
        private IReadOnlyList<DxfEntity> CopyWithConstraints(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            GeoTransform3 move,
            out IReadOnlyList<DxfEntity> brought,
            ProgressSteps steps
        )
        {
            DxfFile target = owner?.File;

            if (target == null || move == null || DxfOcsTransform.IsIdentity(move))
            {
                return CopyCounted(source, owner, true, out brought, steps);
            }

            target.CopyTransform = move;
            target.MovedBlock = owner.Handle;

            try
            {
                return CopyCounted(source, owner, true, out brought, steps);
            }
            finally
            {
                target.CopyTransform = null;
                target.MovedBlock = null;
            }
        }

        /// <summary>
        /// Copies entities together as the overload without <c>withParameters</c>
        /// does; with <paramref name="withParameters"/>, as AutoCAD 2021's WBLOCK command copies, which its .NET
        /// <c>WblockCloneObjects</c> does not: every variable the expressions read comes into the block too, and those they read
        /// in turn, under their own names and with their expressions. Into another drawing, a dimension or LEADER tied into an
        /// external reference loses that tie, as AutoCAD's WBLOCK leaves it; a paste and an INSERT keep it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A line of length d2 = d1/2+Wide, copied with the line of d1 into the model space of a new drawing: without the
        /// parameters it reads d2 = d1/2+7, with them d2 = d1/2+Wide beside Wide = 7, so that Wide set to 9 there moves the
        /// line. A parameter nothing copied reads stays behind. For WBLOCK of a block by name give the block's entities, and
        /// the new drawing's model space as <paramref name="owner"/>.
        /// </para>
        /// <para>
        /// A variable the block holds already under the name and value of a user variable copied stands for it. One of
        /// another value comes under a name of its own, as AutoCAD 2021 brings it: copied where Wide is 100, the Wide = 7 of
        /// d2 = d1/2+Wide comes as Wide1, and the length reads d1/2+Wide1.
        /// </para>
        /// </remarks>
        /// <param name="source">The entities, of this drawing and not erased, each once.</param>
        /// <param name="owner">The block of model space, paper space or a block of a drawing the copies are added to.</param>
        /// <param name="move">What the caller moves the copies by afterwards; null where they stay.</param>
        /// <param name="withParameters">Whether every variable the expressions read comes too, as AutoCAD's WBLOCK command
        /// brings it; false copies as the overload without it does.</param>
        /// <param name="brought">The entities added to the block beside the copies given back.</param>
        /// <returns>The copies, in the order of the entities given.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entities or the block are null.</exception>
        /// <exception cref="ArgumentException">Thrown as by <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/>; nothing is added then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is in no drawing.</exception>
        public IReadOnlyList<DxfEntity> CloneWithConstraints(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            GeoTransform3 move,
            bool withParameters,
            out IReadOnlyList<DxfEntity> brought
        ) => CopyWithConstraints(source, owner, move, withParameters, out brought, null);

        /// <summary>
        /// Copies entities together with their 2D constraints as
        /// <see cref="CloneWithConstraints(IEnumerable{DxfEntity}, DxfBlockTableRecord, GeoTransform3, bool, out IReadOnlyList{DxfEntity})"/>
        /// does, telling how far it has got and giving it up when a token says so.
        /// </summary>
        /// <remarks>
        /// The token is looked at while the copies are made and checked, before anything is written: stopped then, the drawing
        /// copied into saves byte for byte as before the call. Once the copies are being written it is not looked at again,
        /// and the call runs to its end, the constraints with it.
        /// </remarks>
        /// <param name="source">The entities, of this drawing and not erased, each once.</param>
        /// <param name="owner">The block of model space, paper space or a block of a drawing the copies are added to.</param>
        /// <param name="move">What the caller moves the copies by afterwards; null where they stay.</param>
        /// <param name="withParameters">Whether every variable the expressions read comes too, as AutoCAD's WBLOCK command
        /// brings it.</param>
        /// <param name="progress">Told how far the copy has got, as
        /// <see cref="WblockCloneObjects(IEnumerable{DxfEntity}, DxfBlockTableRecord, IProgress{double}, CancellationToken)"/>
        /// tells it; null tells no one.</param>
        /// <param name="stop">What stops the copy.</param>
        /// <param name="brought">The entities added to the block beside the copies given back.</param>
        /// <returns>The copies, in the order of the entities given.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entities or the block are null.</exception>
        /// <exception cref="ArgumentException">Thrown as by the overload without a token; nothing is added then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is in no drawing.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was written.</exception>
        public IReadOnlyList<DxfEntity> CloneWithConstraints(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            GeoTransform3 move,
            bool withParameters,
            IProgress<double> progress,
            CancellationToken stop,
            out IReadOnlyList<DxfEntity> brought
        )
        {
            IReadOnlyList<DxfEntity> made = null;
            IReadOnlyList<DxfEntity> also = null;
            Stoppable(progress, stop, steps =>
                made = CopyWithConstraints(source, owner, move, withParameters, out also, steps)
            );
            brought = also;
            return made;
        }

        private IReadOnlyList<DxfEntity> CopyWithConstraints(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            GeoTransform3 move,
            bool withParameters,
            out IReadOnlyList<DxfEntity> brought,
            ProgressSteps steps
        )
        {
            DxfFile target = owner?.File;

            if (target == null || !withParameters)
            {
                return CopyWithConstraints(source, owner, move, out brought, steps);
            }

            target.CopyParameters = true;

            try
            {
                return CopyWithConstraints(source, owner, move, out brought, steps);
            }
            finally
            {
                target.CopyParameters = false;
            }
        }

        private IReadOnlyList<DxfEntity> CopyCounted(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            bool constraints,
            out IReadOnlyList<DxfEntity> brought,
            ProgressSteps steps = null
        )
        {
            DxfFile target = owner?.File;

            if (target == null || target == File || target.Database == null)
            {
                return CopyTogether(source, owner, target, constraints, out brought, steps);
            }

            DxfFile.CopyLosses begun = target.BeginLosses();
            bool done = false;

            try
            {
                DxfDatabase from = InTheColoursOf(target.Database, ref source);
                IReadOnlyList<DxfEntity> made = from.CopyTogether(
                    source,
                    owner,
                    target,
                    constraints,
                    out brought,
                    steps
                );
                done = true;
                return made;
            }
            finally
            {
                target.EndLosses(begun, done);
            }
        }

        // This drawing as another takes a copy of its entities (InColoursOfThis there), the entities given found in it by their
        // places in their blocks, which the conversion keeps: a file may give no handle, or one twice, which it mends. Itself
        // where an entity is none, erased or of another drawing, for CloneObjects to refuse by name.
        private DxfDatabase InTheColoursOf(DxfDatabase target, ref IEnumerable<DxfEntity> source)
        {
            if (source == null)
            {
                return this;
            }

            var given = new List<DxfEntity>(source);
            source = given;

            if (
                given.Exists(e =>
                    e == null || !e.IsResident || e.IsErased || e.Item.File != File || e.Item.Parent != null
                )
            )
            {
                return this;
            }

            DxfDatabase lowered = target.InColoursOfThis(this);

            if (lowered == this)
            {
                return this;
            }

            var places = new Dictionary<DxfItem, KeyValuePair<DxfBlockTableRecord, int>>();
            var read = new HashSet<DxfBlockTableRecord>();
            var taken = new Dictionary<DxfBlockTableRecord, List<DxfEntity>>();
            var there = new List<DxfEntity>(given.Count);

            foreach (DxfEntity entity in given)
            {
                if (!(entity.Owner is DxfBlockTableRecord owner) || !lowered.BlockTable.Has(owner.Name))
                {
                    return this;
                }

                if (read.Add(owner))
                {
                    int at = 0;

                    foreach (DxfEntity held in owner)
                    {
                        places[held.Item] = new KeyValuePair<DxfBlockTableRecord, int>(owner, at++);
                    }

                    taken[owner] = new List<DxfEntity>(lowered.BlockTable[owner.Name]);
                }

                if (!places.TryGetValue(entity.Item, out KeyValuePair<DxfBlockTableRecord, int> place))
                {
                    return this;
                }

                List<DxfEntity> block = taken[place.Key];

                if (place.Value >= block.Count)
                {
                    return this;
                }

                there.Add(block[place.Value]);
            }

            source = there;
            return lowered;
        }

        private IReadOnlyList<DxfEntity> CopyTogether(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            DxfFile target,
            bool constraints,
            out IReadOnlyList<DxfEntity> brought,
            ProgressSteps steps
        )
        {
            // Within Insert, which copies what makes its blocks dynamic once it ends, or into a drawing that keeps none dynamic.
            if (target == null || target == File || target.Copies != null || !target.KeepsDynamicBlocks)
            {
                return CloneObjects(source, owner, false, constraints, out brought, steps);
            }

            var copied = new DxfFile.InsertCopies { BringsDynamicBlocks = true };
            IReadOnlyList<DxfEntity> copies;
            target.Copies = copied;

            try
            {
                copies = CloneObjects(source, owner, false, constraints, out brought, steps);
            }
            finally
            {
                target.Copies = null;
            }

            if (copied.Dynamic.Count > 0)
            {
                target.CopyDynamicBlocks(File, copied);
            }

            return copies;
        }

        /// <summary>
        /// Copies the entities of a drawing together, their 2D constraints with them, as
        /// <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/> copies a drawing.
        /// </summary>
        internal void CloneDrawing(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            ProgressSteps steps = null
        ) => CloneObjects(source, owner, true, true, out _, steps);

        /// <summary>
        /// Copies entities together as <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> does, with their 2D constraints where
        /// <paramref name="constraints"/> is set; with <paramref name="groups"/>, as
        /// <see cref="Insert(GeometryHelper.Geometry.GeoTransform3, DxfDatabase, bool)"/> copies a drawing, every GROUP of this drawing all of whose
        /// entities are copied comes too, as <see cref="CopyGroups"/> says.
        /// </summary>
        private IReadOnlyList<DxfEntity> CloneObjects(
            IEnumerable<DxfEntity> source,
            DxfBlockTableRecord owner,
            bool groups,
            bool constraints,
            out IReadOnlyList<DxfEntity> brought,
            ProgressSteps steps
        )
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            var entities = new List<DxfEntity>(source);
            var given = new HashSet<DxfItem>();

            foreach (DxfEntity entity in entities)
            {
                if (entity == null)
                {
                    throw new ArgumentException("The entities to copy hold a null.", nameof(source));
                }

                if (!entity.IsResident || entity.IsErased || entity.Item.File != File || entity.Item.Parent != null)
                {
                    throw new ArgumentException(
                        "The "
                            + entity
                            + " is not an entity of this drawing to copy: erased, of another drawing, made in code, or a record that follows another.",
                        nameof(source)
                    );
                }

                if (!given.Add(entity.Item))
                {
                    throw new ArgumentException("The " + entity + " is given twice.", nameof(source));
                }
            }

            DxfFile target = owner.File;

            if (target == null || target.Database == null)
            {
                throw new InvalidOperationException("The block " + owner.Name + " is in no drawing to copy into.");
            }

            // A LEADER copied into another drawing brings the annotation it points at by a hard pointer (340), as AutoCAD's
            // WblockCloneObjects follows one, and a clipped viewport the entity that clips it; the copy of either is not among
            // those given back.
            // Within Insert, a body this drawing cannot be given is left out of what the drawing is copied by.
            HashSet<DxfItem> bodies =
                target != File && target.Losses?.LeavesGiven == true ? LeaveOutBodies(entities, target) : null;

            int count = entities.Count;

            for (int i = 0; target != File && i < count; i++)
            {
                DxfEntity pointed =
                    entities[i] is DxfLeader leader ? leader.Annotation
                    : entities[i] is DxfViewport clipped ? clipped.NonRectClipEntity
                    : null;

                if (
                    pointed != null
                    && pointed.IsResident
                    && !pointed.IsErased
                    && pointed.Item.File == File
                    && pointed.Item.Parent == null
                    && given.Add(pointed.Item)
                )
                {
                    entities.Add(pointed);
                }
            }

            // The dimensions of the constraints copied come with their geometry, and those of constraints left behind stay.
            List<DxfItem> dimensions = null;
            HashSet<DxfItem> unconstrained = null;

            if (constraints)
            {
                File.ConstraintDimensions(owner, entities.ConvertAll(e => e.Item), out dimensions, out unconstrained);
            }

            foreach (DxfItem dimension in dimensions ?? new List<DxfItem>())
            {
                if (given.Add(dimension))
                {
                    entities.Add((DxfEntity)DxfEntity.Of(dimension));
                }
            }

            // Every copy is checked before any is added: a copy refused changes nothing.
            var copies = new List<DxfEntity>(entities.Count);
            var copyOf = new Dictionary<DxfItem, DxfEntity>();
            HashSet<DxfItem> left = null;

            // The blocks the copies bring, and the blocks their INSERTs place, walked together for a round before any is added.
            var blocks = new List<DxfFileBlock>();
            var placed = new List<string>();
            // The entities of the blocks the copies bring, with their copies: the extension dictionaries come with them too.
            List<KeyValuePair<DxfItem, DxfItem>> inBlocks =
                target != File ? new List<KeyValuePair<DxfItem, DxfItem>>() : null;
            // The records of the tables of the drawing copied into are kept by name for the copy, and what is read of this one
            // with them: this drawing is only read, as several threads may copy from it at once.
            target.HoldTableNames();
            bool keeping = false;
            bool bulk = false;
            bool renaming = false;

            // The blocks the walks of the INSERTs find to insert nothing of the owner are kept for the call, as Insert keeps them
            // while it merges blocks, so that a block of 400 lines is walked once for the 2 000 INSERTs of it, not once for each.
            bool keepsRoundless = !owner.IsLayout && target.Roundless == null;

            if (keepsRoundless)
            {
                target.Roundless = new HashSet<DxfBlockTableRecord>();
            }

            try
            {
                steps?.Stage(0.0, 0.4);

                foreach (DxfEntity entity in entities)
                {
                    steps?.At(copies.Count, entities.Count);
                    DxfEntity copy = entity.Clone();
                    copy.Appending(owner);

                    if (copy is DxfMText mtext && !target.HasMarkers)
                    {
                        foreach (DxfEntity text in mtext.R12Texts(target))
                        {
                            target.CheckAdopt(text.Item);
                        }
                    }
                    else
                    {
                        target.CheckAdopt(copy.Item, null, blocks);
                    }

                    if (copy is DxfBlockReference reference)
                    {
                        placed.Add(reference.Name);
                    }

                    copies.Add(copy);
                }

                // One copy alone is walked so as it is added, before anything of it is written.
                if (entities.Count > 1 && blocks.Count > 0)
                {
                    target.CheckRounds(File, blocks, owner.IsLayout ? null : owner.Name, placed, nameof(source));

                    // No block one copy brings takes a name an INSERT in a block another brings gives, as the walk takes it.
                    keeping = target.KeepAnonymousNames(File, blocks);
                }

                // The last look at the token: from here the drawing is written, and the copy is not given up half done.
                steps?.Commit();
                steps?.Stage(0.4, 0.9);
                target.BroughtEntities = inBlocks;

                // The pieces of the copies go into the list of the block's pieces together, so that the pieces after the end of
                // the block are moved once and not once for each copy.
                bulk = target.BeginBulkPlace(owner.EntitySpace?.Block);

                // From here the copies are written: a style of multilines of another drawing that differs from the one of its
                // name there comes under a name of its own, once for the whole copy.
                if (target != File && target.MlineStyles == null)
                {
                    target.MlineStyles = new DxfFile.MlineStyleCopies(false);
                    renaming = true;
                }

                // A border polyline brought into R2018 is left out of the drawing: its copy stays in no block.
                left = target != File ? BordersOf(entities, target) : null;

                for (int i = 0; i < entities.Count; i++)
                {
                    if (
                        left != null && left.Contains(entities[i].Item)
                        || unconstrained != null && unconstrained.Contains(entities[i].Item)
                    )
                    {
                        continue;
                    }

                    steps?.At(i, entities.Count);
                    owner.AppendEntity(copies[i]);
                    copyOf.Add(entities[i].Item, copies[i]);
                }
            }
            finally
            {
                // The resets run even when putting the held pieces in throws, so no stale Roundless set is left behind.
                try
                {
                    if (bulk)
                    {
                        target.StopBulkPlace();
                    }
                }
                finally
                {
                    if (keepsRoundless)
                    {
                        target.Roundless = null;
                    }

                    target.BroughtEntities = null;

                    if (renaming)
                    {
                        target.MlineStyles = null;
                    }

                    if (keeping)
                    {
                        target.ReleaseAnonymousNames();
                    }

                    target.ReleaseTableNames();
                }
            }

            steps?.Stage(0.9, 1.0);

            for (int i = 0; i < entities.Count; i++)
            {
                steps?.At(i, entities.Count);

                if (!copies[i].IsResident)
                {
                    continue;
                }

                target.Copies?.Entity(entities[i].Item, copies[i].Item);
                MapDataHandles(entities[i], copies[i], copyOf);

                // Copied with its border polyline, a framed text names the copy of it.
                if (
                    !target.Supports(1032)
                    && entities[i] is DxfMText words
                    && words.BorderHandle() is string named
                    && ItemByHandle(named) is DxfItem drawn
                    && copyOf.TryGetValue(drawn, out DxfEntity border)
                    && border.IsResident
                )
                {
                    ((DxfMText)copies[i]).NameBorder(border.Handle);
                }
                CopyFields(entities[i], copies[i]);

                if (entities[i] is DxfHatch hatch && hatch.Associative)
                {
                    FollowCopies(hatch, (DxfHatch)copies[i], copyOf);
                }
                else if (entities[i] is DxfLeader leader)
                {
                    DxfEntity annotation = leader.Annotation;
                    var copied = (DxfLeader)copies[i];
                    copied.Annotation =
                        annotation != null && copyOf.TryGetValue(annotation.Item, out DxfEntity made) && made.IsResident
                            ? made
                            : null;
                }
                else if (entities[i] is DxfViewport viewport && copies[i] is DxfViewport shown)
                {
                    // The copy of a clipped viewport names the copy of its boundary where that was copied with it, and lists itself
                    // as its reactor; a viewport copied alone within this drawing keeps its original's boundary, which does not list
                    // it, as AutoCAD's deep clone leaves them. Copied alone into another drawing it brought its boundary (above).
                    DxfEntity boundary = viewport.NonRectClipEntity;

                    if (boundary != null && copyOf.TryGetValue(boundary.Item, out DxfEntity madeBoundary))
                    {
                        shown.TieClip(madeBoundary);
                    }
                    else if (target != File && viewport.NonRectClipOn)
                    {
                        shown.TieClip(null);
                    }
                }
            }

            var fromItems = new List<DxfItem>(entities.Count);
            var toItems = new List<DxfItem>(entities.Count);

            for (int i = 0; i < entities.Count; i++)
            {
                if (copies[i].IsResident)
                {
                    fromItems.Add(entities[i].Item);
                    toItems.Add(copies[i].Item);
                }
            }

            int own = fromItems.Count;
            brought = copies.Skip(count).Where(copy => copy.IsResident).ToList().AsReadOnly();

            foreach (KeyValuePair<DxfItem, DxfItem> carried in inBlocks ?? new List<KeyValuePair<DxfItem, DxfItem>>())
            {
                fromItems.Add(carried.Key);
                toItems.Add(carried.Value);
            }

            target.CopyExtensionEntries(File, fromItems, toItems, target.Copies);
            target.CopyArrays(File, fromItems, toItems);
            target.CopyConstraints(File, fromItems, toItems, own, constraints);
            TieCopiedDimensions(entities, copies, copyOf, inBlocks, target.Copies, owner.IsLayout);

            if (groups)
            {
                if (bodies != null)
                {
                    bodies.UnionWith(left ?? Enumerable.Empty<DxfItem>());
                    left = bodies;
                }

                CopyGroups(target, copyOf, left, owner.IsLayout && target.MlineStyles?.Inserting != true);
            }

            GeometryHelperLog.Info(
                "DxfDatabase: "
                    + entities.Count.ToString(CultureInfo.InvariantCulture)
                    + " entities were copied together into the block "
                    + owner.Name
                    + "."
            );
            return copies.GetRange(0, count).AsReadOnly();
        }

        // Takes out of the entities to copy the bodies the drawing copied into cannot be given, counting each, and gives them;
        // null for none.
        private static HashSet<DxfItem> LeaveOutBodies(List<DxfEntity> entities, DxfFile target)
        {
            HashSet<DxfItem> bodies = null;
            entities.RemoveAll(entity =>
            {
                if (!IsLeftOut(entity, target))
                {
                    return false;
                }

                if (target.Losses.HasBehind(entity.Item))
                {
                    target.Losses.NotMoved(entity.DxfName);
                }
                else
                {
                    target.Losses.Body(entity.DxfName, ((DxfUnknownEntity)entity).HasAcisData);
                }

                (bodies = bodies ?? new HashSet<DxfItem>()).Add(entity.Item);
                return true;
            });
            return bodies;
        }

        private static bool IsLeftOut(DxfEntity entity, DxfFile target) =>
            entity is DxfUnknownEntity body
            && DxfUnknownEntity.IsAcisBody(body.DxfName)
            && (target.Losses?.HasBehind(body.Item) == true || !target.CanTakeBody(body));

        /// <summary>
        /// The border polylines that the framed MTEXTs among <paramref name="entities"/> name, where
        /// <paramref name="target"/> is of R2018 or later and this drawing older: AutoCAD 2021 keeps such a polyline beside
        /// the text before R2018 and draws the frame of R2018 by the text alone. Null where there is none.
        /// </summary>
        private HashSet<DxfItem> BordersOf(List<DxfEntity> entities, DxfFile target)
        {
            if (!target.Supports(1032) || File.Supports(1032))
            {
                return null;
            }

            HashSet<DxfItem> borders = null;

            foreach (DxfEntity entity in entities)
            {
                string handle = (entity as DxfMText)?.BorderHandle();

                if (handle != null && ItemByHandle(handle) is DxfItem drawn && drawn.Type == "LWPOLYLINE")
                {
                    (borders = borders ?? new HashSet<DxfItem>()).Add(drawn);
                }
            }

            return borders;
        }

        /// <summary>
        /// Ties the copy of each associative dimension and leader to the copies of the objects its DIMASSOC names, as AutoCAD's
        /// deep clone keeps one tied to what is copied with it: a reference to an object not copied with it is left out, and a
        /// copy whose objects were none of them copied is tied to nothing. A tie into a block is kept where the INSERT in the
        /// space was copied: to the same objects of the block within a drawing, to their copies in another, the blocks brought
        /// with the copies being in <paramref name="inBlocks"/>, those an Insert merged before in <paramref name="merged"/>.
        /// A dimension or leader copied into a space (<paramref name="intoLayout"/>) without an object is not tied to it, as
        /// AutoCAD's COPY leaves it; taken into a block it stays tied, as AutoCAD's BLOCK leaves it.
        /// </summary>
        private void TieCopiedDimensions(
            List<DxfEntity> entities,
            List<DxfEntity> copies,
            Dictionary<DxfItem, DxfEntity> copyOf,
            List<KeyValuePair<DxfItem, DxfItem>> inBlocks,
            DxfFile.InsertCopies merged,
            bool intoLayout
        )
        {
            Dictionary<DxfItem, DxfItem> brought = null;

            for (int i = 0; i < entities.Count; i++)
            {
                DxfEntity copy = copies[i];

                if (
                    !(
                        entities[i] is DxfDimension && copy is DxfDimension
                        || entities[i] is DxfLeader && copy is DxfLeader
                    )
                    || !copy.IsResident
                    || !copy.Item.File.HoldsObjects
                    || !(DxfDimension.AssocOf(entities[i]) is DxfDimAssoc assoc)
                )
                {
                    continue;
                }

                var references = new List<DxfOsnapPointRef>();

                foreach (DxfOsnapPointRef reference in assoc.PointReferences)
                {
                    // AutoCAD's WBLOCK command drops a tie into an external reference, which a paste and an INSERT keep.
                    if (copy.Item.File.CopyParameters && copy.Item.File != File && IntoXref(reference))
                    {
                        continue;
                    }

                    string Copied(string handle) =>
                        ItemByHandle(handle.Trim()) is DxfItem named
                        && copyOf.TryGetValue(named, out DxfEntity made)
                        && made.IsResident
                            ? made.Handle
                            : null;

                    // An object left out stays the one the copy is tied to in this drawing, as AutoCAD's BLOCK leaves it, and
                    // is no object of another drawing.
                    string Map(string handle) =>
                        Copied(handle)
                        ?? (copy.Item.File == File && !intoLayout ? ItemByHandle(handle.Trim())?.Handle : null);

                    // An object in a block is shared with the copy within the drawing; in another it is what was brought.
                    string Inside(string handle)
                    {
                        if (copy.Item.File == File)
                        {
                            return ItemByHandle(handle.Trim())?.Handle;
                        }

                        if (ItemByHandle(handle.Trim()) is DxfItem named && inBlocks != null)
                        {
                            if (brought == null)
                            {
                                brought = new Dictionary<DxfItem, DxfItem>();

                                foreach (KeyValuePair<DxfItem, DxfItem> pair in inBlocks)
                                {
                                    brought[pair.Key] = pair.Value;
                                }
                            }

                            if (brought.TryGetValue(named, out DxfItem there))
                            {
                                return there.Handle;
                            }
                        }

                        return
                            merged != null
                            && ulong.TryParse(
                                handle.Trim(),
                                NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture,
                                out ulong was
                            )
                            && merged.Entities.TryGetValue(was, out string now)
                            ? now
                            : null;
                    }

                    DxfOsnapPointRef mapped = reference.Mapped(Map, Copied, Inside);

                    if (mapped != null)
                    {
                        references.Add(mapped);
                    }
                }

                if (references.Count == 0)
                {
                    continue;
                }

                if (copy is DxfDimension dimension)
                {
                    dimension.SetDimAssoc(references);
                }
                else
                {
                    DxfDimension.Tie(copy, references);
                }
            }
        }

        /// <summary>Whether a reference names an object of an external reference, its own or one of its last points'.</summary>
        private static bool IntoXref(DxfOsnapPointRef reference)
        {
            for (DxfOsnapPointRef at = reference; at != null; at = at.LastPointReference)
            {
                if (at.XrefHandles.Count > 0 || at.IntersectionXrefHandles.Count > 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gives the copy of an entity a copy of the field of its words (the property TEXT of its extension dictionary), as AutoCAD's
        /// deep clone copies the extension dictionary with the objects it owns, and the copy of each attribute of an INSERT the
        /// field of the attribute it copies.
        /// </summary>
        private static void CopyFields(DxfEntity entity, DxfEntity copy)
        {
            DxfField field = entity.GetField();

            if (field != null && copy.IsResident && copy.Item.File.Supports(1018))
            {
                DxfField.WriteCopy(copy.FieldDictionary(true), "TEXT", field);
            }

            if (entity is DxfBlockReference insert && copy is DxfBlockReference made)
            {
                List<DxfAttributeReference> from = insert.AttributeCollection.ToList();
                List<DxfAttributeReference> to = made.AttributeCollection.ToList();

                for (int i = 0; i < from.Count && i < to.Count; i++)
                {
                    CopyFields(from[i], to[i]);
                }
            }
        }

        /// <summary>
        /// Names in each handle of the copy's extended data (1005) that names an entity copied with it the copy of that entity,
        /// as AutoCAD's map of ids takes it: a LINE whose data names a CIRCLE copied with it names the CIRCLE's copy. Groups
        /// that do not stand in the same places in the copy, as overrides of a dimension style taken to another drawing, are
        /// left as the copy has them.
        /// </summary>
        private void MapDataHandles(DxfEntity entity, DxfEntity copy, Dictionary<DxfItem, DxfEntity> copyOf)
        {
            IReadOnlyList<DxfTypedValue> data = entity.XData;
            bool anyHandle = false;

            for (int k = 0; k < data.Count; k++)
            {
                if (data[k].TypeCode == 1005)
                {
                    anyHandle = true;
                    break;
                }
            }

            if (!anyHandle)
            {
                return;
            }

            var copied = new List<DxfTypedValue>(copy.XData);
            List<KeyValuePair<string, List<DxfTypedValue>>> sourceApps = DxfDBObject.Applications(data, null);
            List<KeyValuePair<string, int>> copySpans = ApplicationSpans(copied);
            bool changed = false;

            foreach (KeyValuePair<string, List<DxfTypedValue>> sourceApp in sourceApps)
            {
                int spanIndex = copySpans.FindIndex(s =>
                    string.Equals(s.Key, sourceApp.Key, StringComparison.OrdinalIgnoreCase)
                );

                if (spanIndex < 0)
                {
                    continue;
                }

                int copyStart = copySpans[spanIndex].Value;
                int copyEnd = spanIndex + 1 < copySpans.Count ? copySpans[spanIndex + 1].Value : copied.Count;
                List<DxfTypedValue> srcGroups = sourceApp.Value;

                if (copyEnd - copyStart != srcGroups.Count)
                {
                    continue;
                }

                for (int i = 1; i < srcGroups.Count; i++)
                {
                    if (srcGroups[i].TypeCode != 1005 || copied[copyStart + i].TypeCode != 1005)
                    {
                        continue;
                    }

                    DxfItem named = ItemByHandle(srcGroups[i].Value.Trim());

                    if (named == null || !copyOf.TryGetValue(named, out DxfEntity made) || !made.IsResident)
                    {
                        continue;
                    }

                    // A drawing with $HANDLING off gives its copy no handle to name: it is no link.
                    copied[copyStart + i] = new DxfTypedValue(1005, made.Handle ?? "0");
                    changed = true;
                }
            }

            if (changed)
            {
                copy.WriteXData(copied, false);
            }
        }

        private static List<KeyValuePair<string, int>> ApplicationSpans(List<DxfTypedValue> groups)
        {
            var spans = new List<KeyValuePair<string, int>>();

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 1001)
                {
                    spans.Add(new KeyValuePair<string, int>(groups[i].Value.Trim(), i));
                }
            }

            return spans;
        }

        /// <summary>
        /// Makes the copy of an associative HATCH follow the copies of the objects its loops follow, where every one of them was
        /// copied with it; else it follows none, as a HATCH copied alone.
        /// </summary>
        private void FollowCopies(DxfHatch hatch, DxfHatch copy, Dictionary<DxfItem, DxfEntity> copyOf)
        {
            var loops = new List<IReadOnlyList<DxfEntity>>();
            bool any = false;

            foreach (List<string> handles in hatch.LoopSources())
            {
                var loop = new List<DxfEntity>();

                foreach (string handle in handles)
                {
                    DxfItem followed = ItemByHandle(handle);

                    if (followed == null || !copyOf.TryGetValue(followed, out DxfEntity made) || !made.IsResident)
                    {
                        GeometryHelperLog.Debug(
                            "DxfDatabase: the HATCH "
                                + hatch.Handle
                                + " was copied without the object "
                                + handle
                                + " it follows, and its copy follows none."
                        );
                        return;
                    }

                    loop.Add(made);
                    any = true;
                }

                loops.Add(loop);
            }

            if (any)
            {
                copy.Follow(loops);
            }
        }

        /// <summary>
        /// Copies each GROUP of this drawing whose entities were all copied into the group dictionary of the drawing they were
        /// copied into: in the order of the dictionary, a group with no entity left out; none into a drawing with no group
        /// dictionary, as one of R12. Its entities' copies in its order, its description and selectability kept. Into model
        /// space or a layout it comes under its own name, or that name and <c>_1</c>, <c>_2</c> and on, the first the
        /// dictionary has not, where it has a group of the name; an anonymous group as the next <c>*A1</c>, <c>*A2</c> and on.
        /// Where <paramref name="keepNames"/> is false, as when a drawing is inserted (<c>Insert</c>) or copied into a block
        /// that is no layout (-XREF Bind), every group comes anonymous, as AutoCAD 2021 brings them.
        /// </summary>
        private void CopyGroups(
            DxfFile target,
            Dictionary<DxfItem, DxfEntity> copyOf,
            HashSet<DxfItem> left,
            bool keepNames
        )
        {
            DxfDBDictionary groups = GroupDictionary;

            if (groups == null)
            {
                return;
            }

            DxfDBDictionary into = target.Database.GroupDictionary;

            foreach (DxfDBDictionaryEntry entry in groups)
            {
                if (!(entry.Value is DxfGroup group) || group.IsErased)
                {
                    continue;
                }

                // A border polyline or a body left out is no longer a member to bring.
                DxfEntity[] members = group.GetAllEntityIds();

                if (left != null)
                {
                    members = members.Where(member => !left.Contains(member.Item)).ToArray();
                }

                var made = new List<DxfEntity>(members.Length);

                foreach (DxfEntity member in members)
                {
                    if (copyOf.TryGetValue(member.Item, out DxfEntity copy) && copy.IsResident)
                    {
                        made.Add(copy);
                    }
                }

                if (members.Length == 0 || made.Count != members.Length)
                {
                    continue;
                }

                if (into == null)
                {
                    GeometryHelperLog.Debug(
                        "DxfDatabase: the group "
                            + entry.Key
                            + " was not copied, the drawing copied into having no group dictionary."
                    );
                    continue;
                }

                // As INSERT, Database.Insert and -XREF Bind copy a drawing, AutoCAD 2021 brings every group as an anonymous one.
                bool anonymous = group.IsAnonymous || !keepNames;
                var copied = new DxfGroup(group.Description, group.Selectable);

                if (anonymous)
                {
                    copied.SetAnonymous();
                }

                into.SetAt(anonymous ? "*" : FreeGroupName(into, entry.Key), copied);
                copied.Append(made);
            }
        }

        /// <summary>A name for a group copied into a dictionary: its own where the dictionary has none of it, else the first of it and <c>_1</c>, <c>_2</c> and on it has not.</summary>
        private static string FreeGroupName(DxfDBDictionary dictionary, string name)
        {
            if (!dictionary.Contains(name))
            {
                return name;
            }

            for (int n = 1; ; n++)
            {
                string candidate = name + "_" + n.ToString(CultureInfo.InvariantCulture);

                if (!dictionary.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
    }
}
