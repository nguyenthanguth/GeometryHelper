using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // Another drawing inserted into this one, as AutoCAD's Database.Insert inserts a database.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Inserts another drawing into this one's model space, as AutoCAD's <c>Insert(transform, dataBase,
        /// preserveSourceDatabase)</c>: every entity of its model space copied into this model space and moved by the
        /// transformation, as <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> copies entities together, and its groups with them, each group
        /// all of whose entities come as an anonymous group (a named <c>G1</c> as <c>*A2</c>, its description kept); and the records
        /// of its tables and its named blocks that this drawing has none of the name of, merged by name, this drawing's own kept
        /// where it has one: its text styles, linetypes, layers, blocks and dimension styles. Its paper space is not inserted.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A drawing of a line from (0, 0, 0) to (10, 0, 0) on the layer steel, inserted by
        /// <c>GeoTransform3.Translation(new GeoVector3(100, 0, 0))</c> into one that has no layer steel, gives this drawing the
        /// line from (100, 0, 0) to (110, 0, 0) and the layer steel as the other drawing has it. A block AutoCAD names itself, a
        /// dimension's <c>*D</c>, comes under a name of its own, as <see cref="DxfBlockTableRecord.AppendEntity"/> says, once
        /// however many entities draw by it: two INSERTs of one <c>*U</c> come as two INSERTs of one copy, as AutoCAD's own
        /// insert keeps one for both; the
        /// external references of the other drawing and what they brought (a name with a | in it) are not merged, but one an
        /// INSERT of its model space places comes with the INSERT, an external reference still: its BLOCK flagged 4, or 12
        /// overlaid, naming its drawing in its 1, with no entities. An INSERT of the other drawing that names a block it has not,
        /// as a drawing read from a file may hold, is copied as it is, naming that block, wherever it stands, in its model space
        /// or in a block merged or brought, as AutoCAD 2021's <c>Insert</c> copies one, placing nothing; where this drawing has
        /// a block of the name, the copy places it. One Debug line of <see cref="GeometryHelperLog"/> says how many there were.
        /// The other's M holding a line and an INSERT of Z, which it has not, gives this drawing M with its INSERT of Z.
        /// </para>
        /// <para>
        /// Every style of multilines of the other drawing comes, used or not, in the order of their names. One that differs
        /// from this drawing's of its name comes under the name and the first free number, as AutoCAD's <c>Insert</c> brings it:
        /// ST1 as ST11, or ST12 where ST11 is taken. STANDARD is this drawing's own. A drawing whose ST1 has its elements 0.5
        /// from the line, inserted into one whose ST1 has them 0.25 away, gives it ST11, by which the MLINE inserted draws.
        /// </para>
        /// <para>
        /// A dynamic block stays dynamic, as AutoCAD's own insert keeps it: its record's extended data
        /// (<c>AcDbDynamicBlockTrueName</c>, <c>AcDbDynamicBlockGUID</c>, <c>AcDbBlockRepETag</c>) and the evaluation graph and
        /// purge preventer of its extension dictionary come with it, each anonymous block standing for it keeps its
        /// <c>AcDbBlockRepBTag</c>, and each INSERT its representation data and the values it keeps, every object copied under a
        /// handle of its own here and every handle among them naming the copies; the classes of the objects are listed. A block
        /// GH_PANEL of a Width of 100 with an INSERT of it set to 200 comes as GH_PANEL, dynamic, with an INSERT that reads
        /// Width 200 and is set again as the one it was copied from. A dynamic block of a name this drawing has is this
        /// drawing's own: the INSERTs copied stand for it where it is dynamic, and are static copies otherwise; and a drawing
        /// older than R2000 (AC1015) takes them all static; one of R2000 to R2007 keeps them dynamic, as AutoCAD 2021 does.
        /// </para>
        /// <para>
        /// Every entity is checked before anything is written, its copy and its copy moved, so that a drawing this one cannot
        /// hold, a SPLINE into one of R12 or an INSERT the transformation would shear, changes nothing; nor does a drawing whose
        /// model space holds an entity of a type the library has no class for and does not move
        /// (<see cref="DxfUnknownEntity"/>, as a SHAPE), by any transformation but the identity, nor one
        /// holding a 3DSOLID, a REGION or a BODY by one that scales unlike along its axes or shears, nor one
        /// holding an OLE2FRAME by one that would turn it. A surface the transformation cannot be given, an EXTRUDEDSURFACE, a
        /// LOFTEDSURFACE, a REVOLVEDSURFACE or a SWEPTSURFACE by any but the identity, is left out and the rest inserted, and
        /// <see cref="CopyWarnings"/> says which: "Left out of the copy, which the library cannot move so: SWEPTSURFACE 2.". A 3DSOLID moved by a move, a turn, a mirror and a scale alike keeps
        /// its body where the rest is put. The
        /// extents of the header grow by the entities where they are moved to. The other drawing is left as it is. A 3DSOLID,
        /// REGION, BODY or surface this drawing's version cannot be given is left out and the rest inserted, as a save in that
        /// version leaves it out; <see cref="CopyWarnings"/> says which.
        /// </para>
        /// </remarks>
        /// <param name="transform">The transformation the entities are moved by.</param>
        /// <param name="dataBase">The drawing to insert, another than this one.</param>
        /// <param name="preserveSourceDatabase">Whether the other drawing is to be kept as it was, as AutoCAD may take objects
        /// out of it otherwise: here it is always kept, so either gives the same.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the drawing is this one, or this drawing cannot hold an entity of it, or
        /// an entity of it refuses the transformation, or a block of it inserts itself, at any depth (X holding an INSERT of X,
        /// or Y one of Z and Z one of Y), which AutoCAD's AUDIT takes out; nothing is written then. A block of it that would
        /// come to insert itself through an INSERT of this drawing of a block it has not is refused too, as
        /// <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> refuses it, the blocks to be merged and those the copies bring walked together
        /// before anything is written: this drawing's P holding an INSERT of M, the other's A a line and M an INSERT of P,
        /// neither A nor M is merged.</exception>
        /// <exception cref="NotSupportedException">Thrown when the transformation is not the identity and model space holds an
        /// entity of a type the library does not move, or a 3DSOLID, REGION or BODY the transformation cannot be given (see
        /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/>); nothing is written then.</exception>
        public void Insert(GeoTransform3 transform, DxfDatabase dataBase, bool preserveSourceDatabase) =>
            InsertModel(transform, dataBase, null);

        /// <summary>
        /// Inserts another drawing into model space as <see cref="Insert(GeoTransform3, DxfDatabase, bool)"/> does, telling how
        /// far it has got and giving it up when a token says so.
        /// </summary>
        /// <remarks>
        /// The token is looked at while the entities are moved and checked, before anything is written into this drawing:
        /// stopped then, this drawing saves byte for byte as before the call. Once the tables are being merged and the copies
        /// written it is not looked at again, and the call runs to its end.
        /// </remarks>
        /// <param name="transform">The transformation the entities are moved by.</param>
        /// <param name="dataBase">The drawing to insert, another than this one.</param>
        /// <param name="preserveSourceDatabase">Whether the other drawing is to be kept as it was: here it always is.</param>
        /// <param name="progress">Told how far the insert has got, as
        /// <see cref="WblockCloneObjects(IEnumerable{DxfEntity}, DxfBlockTableRecord, IProgress{double}, CancellationToken)"/>
        /// tells it; null tells no one.</param>
        /// <param name="stop">What stops the insert.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown as by the overload without a token; nothing is written then.</exception>
        /// <exception cref="NotSupportedException">Thrown as by the overload without a token; nothing is written then.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was written.</exception>
        public void Insert(
            GeoTransform3 transform,
            DxfDatabase dataBase,
            bool preserveSourceDatabase,
            IProgress<double> progress,
            CancellationToken stop
        ) => Stoppable(progress, stop, steps => InsertModel(transform, dataBase, steps));

        private void InsertModel(GeoTransform3 transform, DxfDatabase dataBase, ProgressSteps steps)
        {
            CopyWarnings = new string[0];

            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            CheckSource(dataBase);
            DxfFile.CopyLosses begun = File.BeginLosses();
            File.Losses.LeavesGiven = true;
            bool done = false;

            try
            {
                InsertInto(transform, InColoursOfThis(dataBase), dataBase, steps);
                done = true;
            }
            finally
            {
                File.EndLosses(begun, done);
            }
        }

        // The drawing inserted as this one takes it (dataBase), and as it was given (given), which says what it keeps unread.
        private void InsertInto(GeoTransform3 transform, DxfDatabase dataBase, DxfDatabase given, ProgressSteps steps)
        {
            bool moved = !DxfOcsTransform.IsIdentity(transform);
            var entities = new List<DxfEntity>(dataBase.ModelSpace);
            List<DxfBlockTableRecord> taken = ModelAndBlocksToMerge(given);

            steps?.Stage(0.0, 0.2);

            for (int i = 0; i < entities.Count; i++)
            {
                steps?.At(i, entities.Count);
                DxfEntity entity = entities[i];

                // A body to be left out is not moved either.
                if (moved && !IsLeftOut(entity, File))
                {
                    try
                    {
                        entity.TransformedCopy(transform, false);
                    }
                    catch (NotSupportedException) when (DwgObjectWriter.IsSurface(entity.DxfName))
                    {
                        // One surface does not keep the rest of a drawing out.
                        File.Losses.StaysBehind(entity.Item);
                    }
                }
            }

            IReadOnlyList<DxfTypedValue> least;
            IReadOnlyList<DxfTypedValue> most;
            HashSet<DxfEntity> before;
            var copied = new DxfFile.InsertCopies();
            File.HoldTableNames();
            bool keeping = false;

            try
            {
                File.CopiesDangling = true;
                keeping = File.KeepAnonymousNames(dataBase.File, CheckCopies(dataBase, entities, null, steps));
                // The last look at the token: from here this drawing is written.
                steps?.Commit();
                steps?.Within(0.4, 0.9);
                File.Copies = copied;
                File.MovesCopies = moved;
                File.CopyTransform = moved ? transform : null;
                File.MovedBlock = ModelSpace.Handle;
                File.MlineStyles = new DxfFile.MlineStyleCopies(true);
                MergeTables(dataBase);
                least = File.HeaderOf("$EXTMIN");
                most = File.HeaderOf("$EXTMAX");
                before = new HashSet<DxfEntity>(ModelSpace);
                dataBase.CloneDrawing(entities, ModelSpace, steps);
            }
            finally
            {
                File.MovesCopies = false;
                File.CopyTransform = null;
                File.MovedBlock = null;
                File.Copies = null;
                File.MlineStyles = null;
                File.CopiesDangling = false;

                if (keeping)
                {
                    File.ReleaseAnonymousNames();
                }

                File.ReleaseTableNames();
            }

            File.CopyDynamicBlocks(dataBase.File, copied);

            if (moved)
            {
                // The copies as model space holds them: an MTEXT copied into a drawing of R12 is the TEXTs it was written as.
                var copies = new List<DxfEntity>();

                foreach (DxfEntity entity in ModelSpace)
                {
                    if (!before.Contains(entity))
                    {
                        copies.Add(entity);
                    }
                }

                steps?.Within(0.9, 1.0);

                for (int i = 0; i < copies.Count; i++)
                {
                    steps?.At(i, copies.Count);
                    DxfEntity copy = copies[i];
                    copy.TransformBy(transform);

                    if (copy is DxfDimension || copy is DxfLeader)
                    {
                        DxfDimension.TransformDimAssoc(copy, transform);
                    }
                }

                // The extents hold the copies where they were moved to, not where they were first written.
                if (least != null && most != null)
                {
                    File.SetHeader("$EXTMIN", least);
                    File.SetHeader("$EXTMAX", most);
                }

                foreach (DxfEntity copy in copies)
                {
                    File.GrowExtentsBy(copy.Item);
                }
            }

            File.Losses.Copied(given, taken);
            GeometryHelperLog.Info(
                "DxfDatabase: a drawing of "
                    + entities.Count.ToString(CultureInfo.InvariantCulture)
                    + " entities was inserted into model space."
            );
        }

        /// <summary>
        /// Makes a block of another drawing's model space, as AutoCAD's <c>Insert(blockName, dataBase,
        /// preserveSourceDatabase)</c>: a new block of the name given, its origin the other drawing's base point
        /// (<c>$INSBASE</c>) and its units the other drawing's (<c>$INSUNITS</c>, from R2007), holding a copy of every entity of
        /// that model space, as <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> copies entities together; and the records of the tables, the
        /// named blocks and the styles of multilines merged as <see cref="Insert(GeoTransform3, DxfDatabase, bool)"/> merges
        /// them. Each group of that model space comes into the block as an anonymous group, as AutoCAD brings it. An INSERT of
        /// the block then places the drawing, as AutoCAD's INSERT of a drawing file does.
        /// </summary>
        /// <remarks>
        /// A drawing of a circle of radius 5 about (20, 0), its base point (20, 0, 0), made the block PLATE, gives this drawing
        /// the block PLATE drawn about (20, 0, 0) with the circle in it; nothing is added to model space. Every entity is checked
        /// before anything is written, as the other <c>Insert</c> checks it, and external references, dynamic blocks and INSERTs
        /// of blocks the other drawing has not come as that one says, and so are bodies it cannot be given left out; an INSERT of the other's that names the new block, which it
        /// has not, would place that block inside itself, and is refused so.
        /// </remarks>
        /// <param name="blockName">The name of the new block.</param>
        /// <param name="dataBase">The drawing to insert, another than this one.</param>
        /// <param name="preserveSourceDatabase">Whether the other drawing is to be kept as it was: here it always is.</param>
        /// <returns>The new block.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name is one AutoCAD does not take or that of a block of this
        /// drawing already, or of one of the other drawing (an OUTER of its own would come under the name of the new block), the
        /// drawing is this one, this drawing cannot hold an entity of it, or a block of it inserts itself, at any depth; nothing
        /// is written then. A block of it that would come to insert itself through an INSERT of this drawing of a block it has
        /// not is refused too, as the other <c>Insert</c> refuses it, before anything is written; and so is the new block where
        /// an INSERT of this drawing gives its name and it would come to insert itself through that INSERT: this drawing's P
        /// holding an INSERT of NEWB and the other's model space an INSERT of P, NEWB is not made.</exception>
        public DxfBlockTableRecord Insert(string blockName, DxfDatabase dataBase, bool preserveSourceDatabase) =>
            InsertAsBlock(blockName, dataBase, null);

        /// <summary>
        /// Makes a block of another drawing's model space as <see cref="Insert(string, DxfDatabase, bool)"/> does, telling how
        /// far it has got and giving it up when a token says so.
        /// </summary>
        /// <remarks>
        /// The token is looked at while the entities are checked, before anything is written into this drawing: stopped then,
        /// this drawing saves byte for byte as before the call. Once it is being written the call runs to its end.
        /// </remarks>
        /// <param name="blockName">The name of the new block.</param>
        /// <param name="dataBase">The drawing to insert, another than this one.</param>
        /// <param name="preserveSourceDatabase">Whether the other drawing is to be kept as it was: here it always is.</param>
        /// <param name="progress">Told how far the insert has got, as
        /// <see cref="WblockCloneObjects(IEnumerable{DxfEntity}, DxfBlockTableRecord, IProgress{double}, CancellationToken)"/>
        /// tells it; null tells no one.</param>
        /// <param name="stop">What stops the insert.</param>
        /// <returns>The new block.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown as by the overload without a token; nothing is written then.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was written.</exception>
        public DxfBlockTableRecord Insert(
            string blockName,
            DxfDatabase dataBase,
            bool preserveSourceDatabase,
            IProgress<double> progress,
            CancellationToken stop
        )
        {
            DxfBlockTableRecord made = null;
            Stoppable(progress, stop, steps => made = InsertAsBlock(blockName, dataBase, steps));
            return made;
        }

        private DxfBlockTableRecord InsertAsBlock(string blockName, DxfDatabase dataBase, ProgressSteps steps)
        {
            CopyWarnings = new string[0];

            if (blockName == null)
            {
                throw new ArgumentNullException(nameof(blockName));
            }

            DxfSymbolTable.CheckName(blockName, nameof(blockName));
            CheckSource(dataBase);

            if (BlockTable.Has(blockName))
            {
                throw new ArgumentException(
                    "The drawing has a block named " + blockName + " already, letters of either case the same.",
                    nameof(blockName)
                );
            }

            // A block of the other drawing of the name would be merged, or brought by an INSERT, under the name of the new one.
            if (dataBase.BlockTable.Has(blockName))
            {
                throw new ArgumentException(
                    "The drawing to insert has a block named "
                        + blockName
                        + " of its own, which would come under the same name, letters of either case the same.",
                    nameof(blockName)
                );
            }

            var styles = new DxfFile.MlineStyleCopies(true);
            DxfDatabase given = dataBase;
            List<DxfBlockTableRecord> taken = ModelAndBlocksToMerge(given);
            DxfFile.CopyLosses begun = File.BeginLosses();
            File.Losses.LeavesGiven = true;
            bool done = false;
            DxfBlockTableRecord block;
            List<DxfEntity> entities;

            try
            {
                dataBase = InColoursOfThis(dataBase);
                entities = new List<DxfEntity>(dataBase.ModelSpace);
                block = CopyIntoBlock(
                    dataBase,
                    entities,
                    blockName,
                    styles,
                    null,
                    () =>
                    {
                        var made = new DxfBlockTableRecord { Name = blockName, Origin = dataBase.Insbase };

                        if (File.Supports(1015))
                        {
                            made.Units = dataBase.Insunits;
                        }

                        BlockTable.Add(made);
                        return made;
                    },
                    out _,
                    steps
                );
                File.Losses.Copied(given, taken);
                done = true;
            }
            finally
            {
                File.EndLosses(begun, done);
            }

            GeometryHelperLog.Info(
                "DxfDatabase: a drawing of "
                    + entities.Count.ToString(CultureInfo.InvariantCulture)
                    + " entities was made the block "
                    + blockName
                    + "."
            );
            return block;
        }

        /// <summary>
        /// Copies entities of another drawing's model space into a block of this one, as <see cref="Insert(string, DxfDatabase,
        /// bool)"/> copies them: each checked first, as <see cref="CheckCopies"/> checks them; then what is to be done once they
        /// are found good (<paramref name="checkedFirst"/>); the tables and named blocks merged; the block got
        /// (<paramref name="block"/>) and the entities copied into it. Gives the block, and in <paramref name="copied"/> what was
        /// copied to what.
        /// </summary>
        private DxfBlockTableRecord CopyIntoBlock(
            DxfDatabase dataBase,
            List<DxfEntity> entities,
            string blockName,
            DxfFile.MlineStyleCopies styles,
            Action checkedFirst,
            Func<DxfBlockTableRecord> block,
            out DxfFile.InsertCopies copied,
            ProgressSteps steps = null
        )
        {
            DxfBlockTableRecord made;
            copied = new DxfFile.InsertCopies();
            File.HoldTableNames();
            bool keeping = false;

            try
            {
                File.CopiesDangling = true;
                keeping = File.KeepAnonymousNames(dataBase.File, CheckCopies(dataBase, entities, blockName, steps));
                // The last look at the token: from here this drawing is written.
                steps?.Commit();
                checkedFirst?.Invoke();
                steps?.Within(0.4, 0.9);
                File.Copies = copied;
                File.MlineStyles = styles;
                MergeTables(dataBase);
                made = block();
                dataBase.CloneDrawing(entities, made, steps);
            }
            finally
            {
                File.Copies = null;
                File.MlineStyles = null;
                File.CopiesDangling = false;

                if (keeping)
                {
                    File.ReleaseAnonymousNames();
                }

                File.ReleaseTableNames();
            }

            File.CopyDynamicBlocks(dataBase.File, copied);
            return made;
        }

        // Another drawing as a copy into this one takes it: itself; or, where this one has no true colours (one of R2000 not
        // from a DWG) and the other holds some, or colour books, gradients or transparency, the other as it is saved in this
        // version, under its handles: a colour as the nearest of the index, as AutoCAD 2021 writes it in a DXF of R2000.
        private DxfDatabase InColoursOfThis(DxfDatabase source)
        {
            if (
                !File.Supports(1015)
                || File.TakesTrueColours
                || File.BothR2000(source.File)
                || !source.File.HoldsColoursOfR2004()
            )
            {
                return source;
            }

            var taken = new DxfDatabase(source.InVersion(Version)) { FontSearchPath = source.FontSearchPath };
            taken.File.LoweredFrom = DxfVersions.Number(source.Version);
            File.Losses?.ColoursReduced();
            return taken;
        }

        /// <summary>Refuses a drawing to insert that is none, or this one.</summary>
        private void CheckSource(DxfDatabase dataBase)
        {
            if (dataBase == null)
            {
                throw new ArgumentNullException(nameof(dataBase));
            }

            if (ReferenceEquals(dataBase, this))
            {
                throw new ArgumentException("A drawing is inserted into another, not into itself.", nameof(dataBase));
            }
        }

        /// <summary>
        /// Checks that this drawing can hold a copy of each entity of the other's model space and of its named blocks to be
        /// merged, as <see cref="WblockCloneObjects(System.Collections.Generic.IEnumerable{DxfEntity}, DxfBlockTableRecord)"/> checks its copies, before anything is written; and that no block merged
        /// or brought by a copy would come to insert itself once all are written, nor the new block of a name given
        /// (<paramref name="made"/>) through the INSERTs of model space it is to hold, as <see cref="DxfFile.CheckRounds"/>
        /// walks them. Gives the blocks of the other drawing to be merged and brought.
        /// </summary>
        private List<DxfFileBlock> CheckCopies(
            DxfDatabase source,
            List<DxfEntity> entities,
            string made,
            ProgressSteps steps = null
        )
        {
            string looped = SelfInserted(source);

            if (looped != null)
            {
                throw new ArgumentException(
                    "The block "
                        + looped
                        + " of the drawing to insert inserts itself, by its own INSERTs or theirs, and is not copied: AutoCAD's AUDIT takes such an INSERT out.",
                    "dataBase"
                );
            }

            var all = new List<DxfEntity>(entities);

            // The blocks merged, under their own names, and those the copies bring, walked together for a round: the merge is
            // refused before the first of them is written, not as it comes to the block that would insert itself.
            var brought = new List<DxfFileBlock>();

            foreach (DxfBlockTableRecord block in BlocksToMerge(source))
            {
                all.AddRange(block);

                if (source.File.Blocks.TryGetValue(block.Name, out DxfFileBlock merged))
                {
                    brought.Add(merged);
                }
            }

            // A block of the other drawing an INSERT brings is checked once, with the blocks it inserts, however many INSERTs
            // above it bring it again: nothing is written between the checks.
            var checkedBlocks = new HashSet<DxfFileBlock>();
            var placed = new List<string>();

            steps?.Stage(0.2, 0.4);

            for (int i = 0; i < all.Count; i++)
            {
                steps?.At(i, all.Count);

                // A body this drawing cannot be given is left out of the insert, not checked.
                if (
                    all[i] is DxfUnknownEntity body
                    && DxfUnknownEntity.IsAcisBody(body.DxfName)
                    && !File.CanTakeBody(body)
                )
                {
                    continue;
                }

                DxfEntity copy = all[i].Clone();
                copy.Appending(ModelSpace);

                if (copy is DxfMText mtext && !File.HasMarkers)
                {
                    foreach (DxfEntity text in mtext.R12Texts(File))
                    {
                        File.CheckAdopt(text.Item, checkedBlocks);
                    }
                }
                else
                {
                    File.CheckAdopt(copy.Item, checkedBlocks, brought);
                }

                if (i < entities.Count && copy is DxfBlockReference reference)
                {
                    placed.Add(reference.Name);
                }
            }

            // No round can close where no INSERT of this drawing names a block it has not and none of the other's names the block
            // to be made: the blocks brought then reach this drawing's and stop there, and are walked for nothing.
            if (File.MayNameMissingBlock() || (made != null && !source.File.InsertsNone(made)))
            {
                File.CheckRounds(source.File, brought, made, placed, "dataBase");
            }

            return brought;
        }

        /// <summary>
        /// Copies the records of the other drawing's tables and its named blocks that this drawing has none of the name of: its
        /// text styles, linetypes and layers, then its blocks, each with copies of its entities, then its dimension styles,
        /// which point at blocks; those of its external references left out.
        /// </summary>
        private void MergeTables(DxfDatabase source)
        {
            File.CopyTableRecords(source.File, "STYLE", Missing(source.TextStyleTable, TextStyleTable));
            File.CopyTableRecords(source.File, "LTYPE", Missing(source.LinetypeTable, LinetypeTable));
            File.CopyTableRecords(source.File, "LAYER", Missing(source.LayerTable, LayerTable));

            // Insert brings the styles of multilines before the blocks; -XREF Insert as the entities name them.
            if (File.MlineStyles.Inserting)
            {
                File.InsertMlineStyles(source.File);
            }

            // The blocks found to reach none merged, kept for the rest of the merge, so that 3 000 nested blocks are each walked
            // once to find a round, not once for each block merged above them.
            File.Roundless = new HashSet<DxfBlockTableRecord>();

            try
            {
                foreach (DxfBlockTableRecord block in BlocksToMerge(source))
                {
                    // A block the copy of one before it brought, as a block its INSERT places, is here already.
                    if (BlockTable.Has(block.Name))
                    {
                        continue;
                    }

                    var made = new DxfBlockTableRecord
                    {
                        Name = block.Name,
                        Origin = block.Origin,
                        MadeFlags = block.HasAttributeDefinitions ? 2 : 0,
                    };

                    if (File.Supports(1015))
                    {
                        made.Comments = block.Comments;
                        made.Units = block.Units;
                    }

                    if (File.Supports(1021))
                    {
                        made.Explodable = block.Explodable;
                        made.BlockScaling = block.BlockScaling;
                    }

                    BlockTable.Add(made);

                    // An annotative block stays one, as AutoCAD 2021's Insert merges it (check D35d).
                    if (block.Annotative == DxfAnnotativeStates.True && File.Supports(1015))
                    {
                        made.WriteXData(block.GetXDataForApplication("AcadAnnotative"), false);
                    }

                    File.Copies?.Block(block.Name, made.Name);
                    source.CloneWithConstraints(new List<DxfEntity>(block), made, null, out _);
                    File.KeepAttributeLocks(made);
                }
            }
            finally
            {
                File.Roundless = null;
            }

            File.CopyTableRecords(source.File, "DIMSTYLE", Missing(source.DimStyleTable, DimStyleTable));
        }

        // What an insert takes of the other drawing: its model space, and the blocks to be merged, as they are before it.
        private List<DxfBlockTableRecord> ModelAndBlocksToMerge(DxfDatabase source)
        {
            List<DxfBlockTableRecord> blocks = BlocksToMerge(source);
            blocks.AddRange(source.BlockTable.Where(block => DxfBlockTableRecord.IsModelName(block.Name)));
            return blocks;
        }

        /// <summary>The named blocks of the other drawing this one has none of the name of: not of a layout, not one AutoCAD names itself, no external reference and none it brought.</summary>
        private List<DxfBlockTableRecord> BlocksToMerge(DxfDatabase source)
        {
            var blocks = new List<DxfBlockTableRecord>();

            foreach (DxfBlockTableRecord block in source.BlockTable)
            {
                string name = block.Name;

                if (
                    !block.IsLayout
                    && !block.IsAnonymous
                    && !name.StartsWith("*", StringComparison.Ordinal)
                    && !block.IsFromExternalReference
                    && !block.IsDependent
                    && !BlockTable.Has(name)
                )
                {
                    blocks.Add(block);
                }
            }

            return blocks;
        }

        /// <summary>
        /// The first block of a drawing, in the order of its table, found on a round of INSERTs that comes back to it, its own
        /// INSERT of itself or one through other blocks; null where none does. Each block is walked once, depth first.
        /// </summary>
        private static string SelfInserted(DxfDatabase source)
        {
            var inserts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();

            foreach (DxfBlockTableRecord block in source.BlockTable)
            {
                if (block.IsLayout || inserts.ContainsKey(block.Name))
                {
                    continue;
                }

                var named = new List<string>();

                foreach (DxfEntity entity in block)
                {
                    if (entity is DxfBlockReference reference)
                    {
                        named.Add(reference.Name);
                    }
                }

                inserts.Add(block.Name, named);
                order.Add(block.Name);
            }

            // 1 for a block on the path walked, 2 for one walked whole.
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var path = new Stack<KeyValuePair<string, int>>();

            foreach (string start in order)
            {
                if (state.ContainsKey(start))
                {
                    continue;
                }

                state[start] = 1;
                path.Push(new KeyValuePair<string, int>(start, 0));

                while (path.Count > 0)
                {
                    KeyValuePair<string, int> top = path.Pop();
                    List<string> next = inserts[top.Key];

                    if (top.Value == next.Count)
                    {
                        state[top.Key] = 2;
                        continue;
                    }

                    path.Push(new KeyValuePair<string, int>(top.Key, top.Value + 1));
                    string child = next[top.Value];

                    if (!inserts.ContainsKey(child))
                    {
                        continue;
                    }

                    if (state.TryGetValue(child, out int seen))
                    {
                        if (seen == 1)
                        {
                            return child;
                        }

                        continue;
                    }

                    state[child] = 1;
                    path.Push(new KeyValuePair<string, int>(child, 0));
                }
            }

            return null;
        }

        /// <summary>The names of the records of a table of the other drawing this one's has none of: named, and not brought by an external reference.</summary>
        private static List<string> Missing(DxfSymbolTable theirs, DxfSymbolTable ours)
        {
            var names = new List<string>();

            foreach (DxfSymbolTableRecord record in theirs)
            {
                string name = record.Name;

                if (name.Length > 0 && !record.IsDependent && !ours.Has(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }
    }
}
