using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GeometryHelper.Dxf
{
    // The external references of the drawing, as AutoCAD's Database attaches, overlays and detaches them.
    public sealed partial class DxfDatabase
    {
        // The tables whose records an external reference brings, named after it with a | between.
        private static readonly string[] DependentTables = { "LAYER", "LTYPE", "STYLE", "DIMSTYLE" };

        // The dictionaries of the named object dictionary whose entries binding brings under the reference's name.
        private static readonly string[] BoundDictionaries =
        {
            "ACAD_IMAGE_DICT",
            "ACAD_PDFDEFINITIONS",
            "ACAD_DWFDEFINITIONS",
            "ACAD_DGNDEFINITIONS",
            "ACAD_MLINESTYLE",
            "ACAD_TABLESTYLE",
            "ACAD_MLEADERSTYLE",
        };

        // Those whose entries binding brings whether anything draws by them or not.
        private static readonly string[] BroughtDictionaries =
        {
            "ACAD_MLINESTYLE",
            "ACAD_TABLESTYLE",
            "ACAD_MATERIAL",
        };

        /// <summary>
        /// Attaches another drawing as an external reference, as AutoCAD's <c>AttachXref</c>: a block of the name given whose
        /// BLOCK is flagged an external reference (70 of 4) and names the drawing's path (its 1), with its BLOCK_RECORD from R13
        /// on, and no entities: AutoCAD reads the drawing into it when it opens this one. An INSERT of the block places it, as
        /// <c>new DxfBlockReference(position, xref)</c> appended to model space; until then the block is
        /// <see cref="DxfXrefStatus.Unreferenced"/>.
        /// </summary>
        /// <remarks>
        /// The drawing is not read: the block's origin is the origin, and its <see cref="DxfBlockTableRecord.XrefStatus"/> says
        /// whether the path names a file. <c>db.AttachXref("column.dwg", "COLUMN")</c> writes the BLOCK <c>2 COLUMN, 70 4,
        /// 3 COLUMN, 1 column.dwg</c>.
        /// </remarks>
        /// <param name="fileName">The path of the drawing, as it is to be written: absolute, or from the folder of this one.</param>
        /// <param name="blockName">The name of the block.</param>
        /// <returns>The block.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path or the name is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the path is empty or has a line break in it, or the name is one AutoCAD
        /// does not take or that of a block of the drawing already, letters of either case the same.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no BLOCKS section.</exception>
        public DxfBlockTableRecord AttachXref(string fileName, string blockName) => Xref(fileName, blockName, 4);

        /// <summary>
        /// Overlays another drawing as an external reference, as AutoCAD's <c>OverlayXref</c>: as <see cref="AttachXref"/>
        /// attaches one, its BLOCK flagged an overlay as well (70 of 12), so that a drawing that references this one does not
        /// see it.
        /// </summary>
        /// <param name="fileName">The path of the drawing, as it is to be written.</param>
        /// <param name="blockName">The name of the block.</param>
        /// <returns>The block.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path or the name is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the path is empty or has a line break in it, or the name is one AutoCAD
        /// does not take or that of a block of the drawing already.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the drawing has no BLOCKS section.</exception>
        public DxfBlockTableRecord OverlayXref(string fileName, string blockName) => Xref(fileName, blockName, 12);

        /// <summary>
        /// Detaches an external reference, as AutoCAD's <c>DetachXref</c>: every INSERT of it erased, in model space, paper
        /// space and the blocks, then the records it brought, those named after it with a | (the layer <c>COLUMN|steel</c> and
        /// the like, of the layer, linetype, text style, dimension style and block tables), and last its block. A text or a
        /// dimension of the drawing left written in a text style or dimension style of the reference is put in Standard. A record of the
        /// drawing's own of such a name, its flag 16 not set, stays, as AutoCAD 2021 leaves a layer x|z of the drawing when x is
        /// detached.
        /// </summary>
        /// <param name="xrefBlock">The block of the external reference, of this drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the block is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the block is of another drawing, or is no external reference.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is erased.</exception>
        public void DetachXref(DxfBlockTableRecord xrefBlock)
        {
            if (xrefBlock == null)
            {
                throw new ArgumentNullException(nameof(xrefBlock));
            }

            if (xrefBlock.File != File)
            {
                throw new ArgumentException(
                    "The block " + xrefBlock.Name + " is not of this drawing.",
                    nameof(xrefBlock)
                );
            }

            if (xrefBlock.Gone)
            {
                throw new InvalidOperationException("The block " + xrefBlock.Name + " is erased already.");
            }

            if (!xrefBlock.IsFromExternalReference)
            {
                throw new ArgumentException(
                    "The block " + xrefBlock.Name + " is no external reference to detach.",
                    nameof(xrefBlock)
                );
            }

            string name = xrefBlock.Name;
            string prefix = name + "|";
            IReadOnlyList<DxfBlockReference> inserts = xrefBlock.GetBlockReferences(true);

            foreach (DxfBlockReference insert in inserts)
            {
                insert.Erase();
            }

            // A viewport that froze a layer of the reference freezes it no longer: AutoCAD 2021 audits an error at its handle left.
            List<DxfLayerTableRecord> brought = LayerTable.Where(l => IsBroughtBy(l.Item, prefix)).ToList();

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                if (block.IsLayout && brought.Count > 0)
                {
                    foreach (DxfViewport viewport in block.OfType<DxfViewport>().ToList())
                    {
                        viewport.ThawLayersInViewport(brought);
                    }
                }
            }

            LetGoOfStyles(prefix);
            int dependents = 0;

            foreach (string table in DependentTables)
            {
                foreach (DxfItem item in File.TableItems(table).ToArray())
                {
                    if (IsBroughtBy(item, prefix))
                    {
                        string handle = item.Handle;
                        File.RemoveTableRecord(item, table);
                        dependents++;

                        // The head of the DIMSTYLE table lists its records' handles from R2000 on.
                        if (table == "DIMSTYLE")
                        {
                            DxfDimStyleTable.ListHandle(File, handle, false);
                        }
                    }
                }
            }

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                if (block.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !block.IsLayout)
                {
                    block.Remove();
                    dependents++;
                }
            }

            xrefBlock.Remove();
            GeometryHelperLog.Info(
                "DxfDatabase: the external reference "
                    + name
                    + " was detached, with "
                    + inserts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " INSERTs and "
                    + dependents.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " records it brought."
            );
        }

        // A record an external reference brought: named after it, and flagged so (16). One of the drawing's own may be named so too.
        private bool IsBroughtBy(DxfItem item, string prefix) =>
            DxfReader
                .NameOf(File.ValueOf(item, 2) ?? string.Empty)
                .StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(
                File.ValueOf(item, 70)?.Trim(),
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out int flags
            )
            && (flags & 16) != 0;

        /// <summary>
        /// Binds an external reference, as AutoCAD's <c>BindXrefs</c> binds one: its block made an ordinary block, its origin
        /// the base point of its drawing (<c>$INSBASE</c>) and its path kept, holding a copy of every entity of that drawing's
        /// model space, its INSERTs placing it as they placed the reference; and the records that drawing's entities draw by
        /// brought with them. Bound (<paramref name="insertBind"/> false), each layer, linetype, text style, dimension style and
        /// named block of the drawing comes under the reference's name, <c>$0$</c> and its own, the 0 raised past a name the
        /// drawing has (<c>GRID$1$WALL</c> where <c>GRID$0$WALL</c> is taken), as AutoCAD 2021's -XREF Bind names them; layer 0,
        /// Defpoints, ByBlock, ByLayer and Continuous are this drawing's. Inserted (true), each keeps its own name and is merged
        /// by name, this drawing's own kept, as <see cref="Insert(string, DxfDatabase, bool)"/> merges them. Either way, a layer,
        /// linetype or text style of the reference that this drawing has a record of its own of under the reference's name, its
        /// layer <c>GRID|WALL</c> with flag 16 not set, is that record: AutoCAD 2021 keeps the reference's objects on it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The records the reference brought into this drawing (the layer <c>GRID|WALL</c> and the like, of the layer, linetype,
        /// text style and dimension style tables) take the new names in their places, with what this drawing set on them, as
        /// AutoCAD keeps a layer's colour changed in the drawing: <c>GRID|WALL</c> made red here becomes the red layer
        /// <c>GRID$0$WALL</c>, no longer of a reference, its <c>AcXRefLayerPropertyOverride</c> data taken out. Inserted,
        /// <c>GRID|WALL</c> becomes <c>WALL</c>, or goes where the drawing has a WALL of its own, what drew on it drawing on
        /// that. Blocks named after the reference are taken out, and come again from its drawing.
        /// </para>
        /// <para>
        /// The definitions of images and of PDF, DWF and DGN underlays, the styles of multilines, tables and multileaders and
        /// the materials of the drawing come too, as AutoCAD 2021 brings them. Bound, an entry comes under the reference's name,
        /// <c>GRID$0$plan - 1</c> beside a <c>plan - 1</c> of this drawing, so that each underlay and image shows its own file;
        /// a multileader style under <c>Xref$0$</c> and its own, as AutoCAD names it, STANDARD kept as this drawing's; a
        /// material by its own name. Inserted, each is merged by name, this drawing's own kept: an image of the drawing
        /// referenced then shows this drawing's file of the name, as after AutoCAD's Insert. The styles of multilines and of
        /// tables and the materials come whether anything draws by them or not.
        /// </para>
        /// <para>
        /// A style of multilines that differs from this drawing's of its name comes, inserted, under the name and a number,
        /// ST1 as ST11 (or ST12 where ST11 is taken), and its multilines draw by that: STANDARD too, as STANDARD1. It differs
        /// by its fill, caps, joints, end angles or an element's offset, colour or linetype, not by its description. The groups
        /// of the drawing whose entities are all in its model space come into the block as anonymous groups, G1 as <c>*A2</c>
        /// with its description and selectability, as after -XREF Bind. A dimension of this drawing tied to an object in the
        /// model space of the reference is tied to its copy in the block, through the INSERT, and follows it still.
        /// </para>
        /// <para>
        /// A drawing of a line on WALL, its base point (100, 50, 0), bound as GRID gives the block GRID drawn about (100, 50, 0)
        /// with the line on <c>GRID$0$WALL</c>. Inserted (<paramref name="insertBind"/> true), if the drawing referenced holds a
        /// named block of the reference's own name (letters of either case the same), that inner block is ignored as a duplicate
        /// of the bound block unless the reference's model space reaches it through the merged block graph; where it would cause
        /// a self-reference, the inner block is renamed to <c>&lt;own&gt;$0$</c> (raising the number past any block of the
        /// referenced drawing or any block of this drawing that reaches the reference), matching AutoCAD 2021's
        /// <c>-XREF Bind</c> (<c>BINDTYPE = 1</c>). An external reference of the drawing an INSERT of its model space places comes
        /// with the INSERT, an external reference still, as <see cref="Insert(string, DxfDatabase, bool)"/> brings one, to be
        /// bound in its turn; one overlaid is left out, as a drawing that references this one does not see it. The drawing
        /// given is left as it is: it is copied, and the copy renamed. Every entity is checked before anything is written, as
        /// <c>Insert</c> checks it, and a body this drawing's version cannot be given is left out as there:
        /// <see cref="CopyWarnings"/> says which. The bound block has no <see cref="DxfBlockTableRecord.Units"/>, whatever the
        /// reference gave it: a reference in millimetres attached and bound in AutoCAD 2021 leaves a block of no unit, while
        /// the blocks it brought keep their own.
        /// </para>
        /// </remarks>
        /// <param name="xrefBlock">The block of the external reference, of this drawing.</param>
        /// <param name="xrefDatabase">The drawing it references, as read from its file; another than this one.</param>
        /// <param name="insertBind">Whether the records keep their own names (Insert) rather than coming under the reference's
        /// (Bind).</param>
        /// <exception cref="ArgumentNullException">Thrown when the block or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the block is of another drawing or is no external reference; when the
        /// drawing is this one; or when this drawing cannot hold an entity of it, or a block of it inserts itself, as
        /// <c>Insert</c> refuses them. Nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is erased.</exception>
        public void BindXref(DxfBlockTableRecord xrefBlock, DxfDatabase xrefDatabase, bool insertBind) =>
            Bind(xrefBlock, xrefDatabase, insertBind, null);

        /// <summary>
        /// Binds an external reference as <see cref="BindXref(DxfBlockTableRecord, DxfDatabase, bool)"/> does, telling how far it
        /// has got and giving it up when a token says so.
        /// </summary>
        /// <remarks>
        /// The token is looked at while the reference's drawing is copied and checked, before anything is written: stopped
        /// then, this drawing saves byte for byte as before the call. Once it is being written it is not looked at again, and
        /// the call runs to its end.
        /// </remarks>
        /// <param name="xrefBlock">The block of the external reference, of this drawing.</param>
        /// <param name="xrefDatabase">The drawing it references, as read from its file; another than this one.</param>
        /// <param name="insertBind">Whether the records keep their own names (Insert) rather than coming under the reference's
        /// (Bind).</param>
        /// <param name="progress">Told how far the binding has got, as
        /// <see cref="WblockCloneObjects(IEnumerable{DxfEntity}, DxfBlockTableRecord, IProgress{double}, CancellationToken)"/>
        /// tells it; null tells no one.</param>
        /// <param name="stop">What stops the binding.</param>
        /// <exception cref="ArgumentNullException">Thrown when the block or the drawing is null.</exception>
        /// <exception cref="ArgumentException">Thrown as by the overload without a token; nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the block is erased.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was written.</exception>
        public void BindXref(
            DxfBlockTableRecord xrefBlock,
            DxfDatabase xrefDatabase,
            bool insertBind,
            IProgress<double> progress,
            CancellationToken stop
        ) => Stoppable(progress, stop, steps => Bind(xrefBlock, xrefDatabase, insertBind, steps));

        private void Bind(DxfBlockTableRecord xrefBlock, DxfDatabase xrefDatabase, bool insertBind, ProgressSteps steps)
        {
            CopyWarnings = new string[0];

            if (xrefBlock == null)
            {
                throw new ArgumentNullException(nameof(xrefBlock));
            }

            if (xrefBlock.File != File)
            {
                throw new ArgumentException(
                    "The block " + xrefBlock.Name + " is not of this drawing.",
                    nameof(xrefBlock)
                );
            }

            if (xrefBlock.Gone)
            {
                throw new InvalidOperationException("The block " + xrefBlock.Name + " is erased already.");
            }

            if (!xrefBlock.IsFromExternalReference)
            {
                throw new ArgumentException(
                    "The block " + xrefBlock.Name + " is no external reference to bind.",
                    nameof(xrefBlock)
                );
            }

            CheckSource(xrefDatabase);
            string name = xrefBlock.Name;
            // A copy of the reference as it holds itself, not read anew as a DXF given to be read.
            var source = new DxfDatabase(DxfFile.Parse(xrefDatabase.File.ToText()));
            steps?.Check();

            // The new names of the records of each table, by their own: the reference's name, $0$ and their own, the number
            // raised past the names this drawing and the copy have; their own where inserted.
            var renamed = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

            foreach (string table in DependentTables)
            {
                renamed[table] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            Dictionary<string, Dictionary<string, string>> bars = OwnBarRecords(source, name);

            if (!insertBind)
            {
                RenameBound(source, name, renamed, bars);
                RenameBoundDefinitions(source, name);
            }
            else
            {
                RenameTables(source.File, bars);
            }

            DxfDatabase renamedOnly = source;
            source = InColoursOfThis(source);
            var entities = new List<DxfEntity>();
            steps?.Stage(0.0, 0.2);
            int drawn = steps == null ? 0 : source.ModelSpace.Count;
            int seen = 0;

            foreach (DxfEntity entity in source.ModelSpace)
            {
                steps?.At(seen++, drawn);

                // An overlay of the drawing is not seen through it, and does not come.
                if (
                    entity is DxfBlockReference reference
                    && source.BlockTable.Has(reference.Name)
                    && source.BlockTable[reference.Name].IsFromOverlayReference
                )
                {
                    continue;
                }

                entities.Add(entity);
            }

            if (insertBind)
            {
                RenameSelfNamedBlock(source, entities, name);
            }

            DxfFile.CopyLosses begun = File.BeginLosses();
            File.Losses.LeavesGiven = true;
            bool done = false;
            DxfFile.InsertCopies copied;

            if (source != renamedOnly)
            {
                File.Losses.ColoursReduced();
            }

            try
            {
                CopyIntoBlock(
                    source,
                    entities,
                    name,
                    new DxfFile.MlineStyleCopies(false),
                    () => TakeDependents(name, insertBind, renamed),
                    () =>
                    {
                        File.BringDefinitions(source.File, BroughtDictionaries);
                        xrefBlock.MakeBound();

                        // A bound block keeps no unit of the reference's, as AutoCAD 2021 leaves it (Bind and Insert alike).
                        xrefBlock.Units = DxfUnits.Undefined;
                        xrefBlock.Origin = source.Insbase;
                        return xrefBlock;
                    },
                    out copied,
                    steps
                );
                done = true;
            }
            finally
            {
                File.EndLosses(begun, done);
            }

            TieToBound(xrefBlock, copied);

            GeometryHelperLog.Info(
                "DxfDatabase: the external reference "
                    + name
                    + " was "
                    + (insertBind ? "inserted" : "bound")
                    + ", with "
                    + entities.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " entities."
            );
        }

        /// <summary>
        /// Ties the dimensions tied to objects of an external reference to their copies in the block it was bound to, as
        /// AutoCAD 2021 does: the INSERT becomes the way into the block, and the object is named by the handle of its copy, not
        /// by its handle in the other file. AutoCAD's own file names that handle still and loses the tie once it is opened again.
        /// A tie to an object of a block of the reference is left as it was.
        /// </summary>
        private void TieToBound(DxfBlockTableRecord bound, DxfFile.InsertCopies copied)
        {
            foreach (DxfBlockTableRecord block in BlockTable)
            {
                foreach (DxfDimension dimension in block.OfType<DxfDimension>().ToList())
                {
                    DxfDimAssoc assoc = dimension.DimAssoc;

                    if (assoc == null)
                    {
                        continue;
                    }

                    // Only a tie into the reference is written anew; one to an object the drawing has not stays as it was.
                    IReadOnlyList<DxfOsnapPointRef> were = assoc.PointReferences;
                    List<DxfOsnapPointRef> references = were.Select(r => r.Bound(Bound)).ToList();

                    if (!references.SequenceEqual(were))
                    {
                        DxfDimension.Tie(dimension, references);
                    }
                }
            }

            // The copy of an object of the reference, by the handles of the INSERT it is seen through and its own there.
            string Bound(string insert, string named) =>
                ItemByHandle(insert.Trim()) is DxfItem item
                && DxfEntity.Of(item) is DxfBlockReference placed
                && string.Equals(placed.Name, bound.Name, StringComparison.OrdinalIgnoreCase)
                && ulong.TryParse(
                    named.Trim(),
                    System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out ulong was
                )
                && copied.Entities.TryGetValue(was, out string now)
                    ? now
                    : null;
        }

        /// <summary>
        /// In Insert bind mode, resolves a named block of <paramref name="source"/> sharing the reference's
        /// <paramref name="name"/>: if <paramref name="entities"/> reaches it through the merged block graph, renames it in
        /// <paramref name="source"/> to <c>&lt;own&gt;$0$</c> (raising the counter past any block of <paramref name="source"/>
        /// or any block of this drawing that reaches <paramref name="name"/>) to prevent a self-reference; otherwise leaves it
        /// to be ignored as a duplicate of the bound block, matching AutoCAD 2021. One case departs on purpose: when
        /// <c>&lt;own&gt;$0$</c> is already a block of <paramref name="source"/>, AutoCAD 2021 reuses that name and drops
        /// the drawing's own block as a duplicate; here the counter moves on and both blocks are kept.
        /// </summary>
        private void RenameSelfNamedBlock(DxfDatabase source, List<DxfEntity> entities, string name)
        {
            if (!source.BlockTable.Has(name))
            {
                return;
            }

            DxfBlockTableRecord inner = source.BlockTable[name];

            if (
                inner.IsLayout
                || inner.IsAnonymous
                || inner.Name.StartsWith("*", StringComparison.Ordinal)
                || inner.IsFromExternalReference
                || inner.IsDependent
            )
            {
                return;
            }

            // If a block of the source already inserts itself, let CheckCopies refuse it under its original name.
            if (SelfInserted(source) != null)
            {
                return;
            }

            if (!ReachesBlock(source, entities, true, name, true))
            {
                return;
            }

            string own = inner.Name;

            for (int i = 0; ; i++)
            {
                string candidate = own + "$" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "$";

                if (source.BlockTable.Has(candidate))
                {
                    continue;
                }

                if (BlockTable.Has(candidate) && ReachesBlock(source, BlockTable[candidate], false, name, false))
                {
                    continue;
                }

                inner.Name = candidate;
                return;
            }
        }

        /// <summary>
        /// Walks INSERTs in the merged block graph (this drawing's block where a named block exists here, else
        /// <paramref name="source"/>'s; anonymous blocks of <paramref name="source"/> always from <paramref name="source"/>)
        /// starting from <paramref name="startEntities"/>, and reports whether <paramref name="targetName"/> is reached. When
        /// <paramref name="sourceOnlyHit"/> is true, only an INSERT inside <paramref name="source"/> counts as hitting
        /// <paramref name="targetName"/>.
        /// </summary>
        private bool ReachesBlock(
            DxfDatabase source,
            IEnumerable<DxfEntity> startEntities,
            bool startFromSource,
            string targetName,
            bool sourceOnlyHit
        )
        {
            var seenHost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenSource = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<KeyValuePair<bool, IEnumerable<DxfEntity>>>();
            queue.Enqueue(new KeyValuePair<bool, IEnumerable<DxfEntity>>(startFromSource, startEntities));

            while (queue.Count > 0)
            {
                KeyValuePair<bool, IEnumerable<DxfEntity>> current = queue.Dequeue();
                bool fromSource = current.Key;

                foreach (DxfEntity entity in current.Value)
                {
                    if (!(entity is DxfBlockReference reference))
                    {
                        continue;
                    }

                    string child = reference.Name;

                    if (child.Length == 0)
                    {
                        continue;
                    }

                    if (string.Equals(child, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (fromSource || !sourceOnlyHit)
                        {
                            return true;
                        }

                        continue;
                    }

                    bool sourceAnonymous =
                        fromSource
                        && child.StartsWith("*", StringComparison.Ordinal)
                        && source.BlockTable.Has(child)
                        && !source.BlockTable[child].IsLayout;

                    if (sourceAnonymous)
                    {
                        if (seenSource.Add(child))
                        {
                            queue.Enqueue(
                                new KeyValuePair<bool, IEnumerable<DxfEntity>>(true, source.BlockTable[child])
                            );
                        }

                        continue;
                    }

                    if (BlockTable.Has(child))
                    {
                        if (seenHost.Add(child))
                        {
                            queue.Enqueue(new KeyValuePair<bool, IEnumerable<DxfEntity>>(false, BlockTable[child]));
                        }
                    }
                    else if (source.BlockTable.Has(child) && !source.BlockTable[child].IsFromOverlayReference)
                    {
                        if (seenSource.Add(child))
                        {
                            queue.Enqueue(
                                new KeyValuePair<bool, IEnumerable<DxfEntity>>(true, source.BlockTable[child])
                            );
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The layers, linetypes and text styles of a copy of a drawing referenced that this drawing has records of its own of
        /// under the reference's name, a | between, each by its own name with that record's: AutoCAD 2021 keeps the
        /// reference's objects on this drawing's layer x|WALL, bound and inserted, and makes no x$0$WALL.
        /// </summary>
        private Dictionary<string, Dictionary<string, string>> OwnBarRecords(DxfDatabase source, string name)
        {
            var found = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            string prefix = name + "|";

            foreach (string table in new[] { "LAYER", "LTYPE", "STYLE" })
            {
                // This drawing's own records under the reference's name, each by the rest of its name, gathered in one walk.
                var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var theirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                found[table] = theirs;

                foreach (DxfItem item in File.TableItems(table))
                {
                    string record = DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty);

                    if (record.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !IsBroughtBy(item, prefix))
                    {
                        mine[record.Substring(prefix.Length)] = record;
                    }
                }

                if (mine.Count == 0)
                {
                    continue;
                }

                foreach (DxfItem item in source.File.TableItems(table))
                {
                    string record = DxfReader.NameOf(source.File.ValueOf(item, 2) ?? string.Empty);

                    if (!IsInEveryDrawing(table, record) && mine.TryGetValue(record, out string kept))
                    {
                        theirs[record] = kept;
                    }
                }
            }

            return found;
        }

        // Layer 0, Defpoints, ByBlock, ByLayer and Continuous are this drawing's, whatever it has under the reference's name:
        // AutoCAD 2021 kept a reference's lines on 0 and Defpoints, Continuous, in a drawing with x|0, x|Defpoints and
        // x|Continuous of its own.
        private static bool IsInEveryDrawing(string table, string record) =>
            table == "LAYER"
                ? record == "0" || string.Equals(record, "Defpoints", StringComparison.OrdinalIgnoreCase)
                : table == "LTYPE"
                    && (
                        string.Equals(record, "ByBlock", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(record, "ByLayer", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(record, "Continuous", StringComparison.OrdinalIgnoreCase)
                    );

        /// <summary>Renames the layers, linetypes and text styles of a copy of a drawing, with what draws by each.</summary>
        private static void RenameTables(DxfFile file, Dictionary<string, Dictionary<string, string>> renamed)
        {
            RenameRecords(file, "LAYER", renamed["LAYER"]);
            file.Rename(
                new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" },
                (type, code) => code == 8 && type != "XRECORD",
                1003,
                renamed["LAYER"]
            );
            RenameRecords(file, "LTYPE", renamed["LTYPE"]);
            file.Rename(new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" }, NamesLinetype, -1, renamed["LTYPE"]);
            RenameRecords(file, "STYLE", renamed["STYLE"]);
            file.Rename(
                new[] { "ENTITIES", "BLOCKS", "OBJECTS" },
                DxfTextStyleTableRecord.NamesStyle,
                -1,
                renamed["STYLE"]
            );
        }

        /// <summary>
        /// Renames the records of a copy of a drawing referenced as binding names them: <c>GRID$0$WALL</c> for its layer WALL,
        /// the number raised past a name this drawing or the copy has; layer 0, Defpoints, ByBlock, ByLayer, Continuous, the
        /// records of its own references and the blocks and layers AutoCAD names itself (<c>*ADSK_ASSOC_ENTITY_BACKUPS</c>, the
        /// star of which it takes at the front of a name alone) keep theirs. Each new name is kept by table.
        /// </summary>
        private void RenameBound(
            DxfDatabase source,
            string name,
            Dictionary<string, Dictionary<string, string>> renamed,
            Dictionary<string, Dictionary<string, string>> bars
        )
        {
            var layers = new List<DxfLayerTableRecord>();

            foreach (DxfLayerTableRecord layer in source.LayerTable)
            {
                if (
                    !layer.IsDependent
                    && layer.Name.Length > 0
                    && layer.Name != "0"
                    && !string.Equals(layer.Name, "Defpoints", StringComparison.OrdinalIgnoreCase)
                    && !layer.Name.StartsWith("*", StringComparison.Ordinal)
                )
                {
                    layers.Add(layer);
                }
            }

            var linetypes = new List<DxfLinetypeTableRecord>();

            foreach (DxfLinetypeTableRecord linetype in source.LinetypeTable)
            {
                string own = linetype.Name;

                if (
                    !linetype.IsDependent
                    && own.Length > 0
                    && !string.Equals(own, "ByBlock", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(own, "ByLayer", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(own, "Continuous", StringComparison.OrdinalIgnoreCase)
                )
                {
                    linetypes.Add(linetype);
                }
            }

            var styles = new List<DxfTextStyleTableRecord>();

            foreach (DxfTextStyleTableRecord style in source.TextStyleTable)
            {
                if (!style.IsDependent && !style.IsShapeFile && style.Name.Length > 0)
                {
                    styles.Add(style);
                }
            }

            var dimensionStyles = new List<DxfDimStyleTableRecord>();

            foreach (DxfDimStyleTableRecord style in source.DimStyleTable)
            {
                if (!style.IsDependent && style.Name.Length > 0)
                {
                    dimensionStyles.Add(style);
                }
            }

            var blocks = new List<DxfBlockTableRecord>();

            foreach (DxfBlockTableRecord block in source.BlockTable)
            {
                if (
                    !block.IsLayout
                    && !block.IsAnonymous
                    && !block.Name.StartsWith("*", StringComparison.Ordinal)
                    && !block.IsFromExternalReference
                    && !block.IsDependent
                )
                {
                    blocks.Add(block);
                }
            }

            GiveBoundNames(renamed["LAYER"], layers.ConvertAll(r => r.Name), LayerTable, source.LayerTable, name);
            GiveBoundNames(
                renamed["LTYPE"],
                linetypes.ConvertAll(r => r.Name),
                LinetypeTable,
                source.LinetypeTable,
                name
            );
            GiveBoundNames(
                renamed["STYLE"],
                styles.ConvertAll(r => r.Name),
                TextStyleTable,
                source.TextStyleTable,
                name
            );
            GiveBoundNames(
                renamed["DIMSTYLE"],
                dimensionStyles.ConvertAll(r => r.Name),
                DimStyleTable,
                source.DimStyleTable,
                name
            );
            var blockNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            GiveBoundNames(blockNames, blocks.ConvertAll(r => r.Name), BlockTable, source.BlockTable, name);

            // Layers, linetypes, text styles, dimension styles and blocks each renamed in one walk of the copy, their records first;
            // a style AutoCAD keeps for a kind of dimension (D1$0 of D1) by its own name, and a block with every
            // INSERT of it. One walk for each table, not one for each record: 182 blocks of a drawing of 43 MB took 14.7 s.
            foreach (KeyValuePair<string, Dictionary<string, string>> table in bars)
            {
                foreach (KeyValuePair<string, string> record in table.Value)
                {
                    renamed[table.Key][record.Key] = record.Value;
                }
            }

            DxfFile file = source.File;
            RenameTables(file, renamed);

            DxfDimStyleTableRecord.Rename(file, dimensionStyles, renamed["DIMSTYLE"]);
            DxfBlockTableRecord.Rename(file, blocks, blockNames);
        }

        /// <summary>
        /// Renames the definitions of a copy of a drawing referenced as binding names them (<c>GRID$0$XM</c>), the number raised
        /// past a name either drawing's dictionary has; a multileader style <c>Xref$0$</c> and its own, STANDARD left.
        /// </summary>
        private void RenameBoundDefinitions(DxfDatabase source, string name)
        {
            DxfDBDictionary root = source.NamedObjectsDictionary;

            foreach (string dictionary in BoundDictionaries)
            {
                if (root == null || !root.Contains(dictionary))
                {
                    continue;
                }

                if (!(root.GetAt(dictionary) is DxfDBDictionary entries))
                {
                    continue;
                }

                DxfDBDictionary mine =
                    NamedObjectsDictionary?.Contains(dictionary) == true
                        ? NamedObjectsDictionary.GetAt(dictionary) as DxfDBDictionary
                        : null;
                bool multileader = dictionary == "ACAD_MLEADERSTYLE";
                var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var names = new List<string>();

                foreach (DxfDBDictionaryEntry entry in entries)
                {
                    names.Add(entry.Key);
                }

                var renames = new List<KeyValuePair<string, string>>(names.Count);
                var styles = new List<KeyValuePair<DxfMlineStyle, string>>();

                foreach (string own in names)
                {
                    if (multileader && string.Equals(own, "Standard", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // AutoCAD binds a style of multilines by the name it has itself, STANDARD in capitals.
                    var style = entries.GetAt(own) as DxfMlineStyle;
                    string bound = BoundName(
                        multileader ? "Xref" : name,
                        style?.Name ?? own,
                        candidate => entries.Contains(candidate) || mine?.Contains(candidate) == true,
                        given
                    );

                    if (style != null)
                    {
                        styles.Add(new KeyValuePair<DxfMlineStyle, string>(style, bound));
                    }
                    else
                    {
                        renames.Add(new KeyValuePair<string, string>(own, bound));
                    }
                }

                entries.SetNames(renames);
                source.GiveMlineStyleNames(entries, styles);
            }
        }

        /// <summary>
        /// Gives each name of a table of the copy its bound name, <c>GRID$0$WALL</c>, the number raised past a name either
        /// drawing's table has or one given already.
        /// </summary>
        private static void GiveBoundNames(
            Dictionary<string, string> renamed,
            List<string> names,
            DxfSymbolTable ours,
            DxfSymbolTable theirs,
            string prefix
        )
        {
            var given = new HashSet<string>(renamed.Values, StringComparer.OrdinalIgnoreCase);

            foreach (string own in names)
            {
                renamed[own] = BoundName(prefix, own, ours, theirs, given);
            }
        }

        /// <summary>The first of <c>GRID$0$WALL</c>, <c>GRID$1$WALL</c> and on that neither table has nor was given already.</summary>
        private static string BoundName(
            string prefix,
            string own,
            DxfSymbolTable ours,
            DxfSymbolTable theirs,
            HashSet<string> given
        ) => BoundName(prefix, own, name => ours.Has(name) || (theirs != null && theirs.Has(name)), given);

        /// <summary>The first of <c>GRID$0$WALL</c>, <c>GRID$1$WALL</c> and on that is not taken nor was given already.</summary>
        private static string BoundName(string prefix, string own, Func<string, bool> taken, HashSet<string> given)
        {
            for (int i = 0; ; i++)
            {
                string name = prefix + "$" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "$" + own;

                if (!taken(name) && given.Add(name))
                {
                    return name;
                }
            }
        }

        /// <summary>Whether a group names a linetype by its name: the 6 of an entity, a layer or a style of multilines, not a dimension style's first arrow.</summary>
        internal static bool NamesLinetype(string type, int code) =>
            code == 6 && type != "XRECORD" && type != "LTYPE" && type != "DIMSTYLE";

        /// <summary>Writes the new name of each record of a table the map renames, its flags of an external reference cleared.</summary>
        private static void RenameRecords(DxfFile file, string table, Dictionary<string, string> renamed)
        {
            if (renamed.Count == 0)
            {
                return;
            }

            foreach (DxfItem item in file.TableItems(table).ToArray())
            {
                if (renamed.TryGetValue(DxfReader.NameOf(file.ValueOf(item, 2) ?? string.Empty), out string to))
                {
                    int flags = int.TryParse(
                        file.ValueOf(item, 70)?.Trim(),
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int read
                    )
                        ? read
                        : 0;
                    file.SetValues(
                        item,
                        new[]
                        {
                            new KeyValuePair<int, string>(2, to),
                            new KeyValuePair<int, string>(
                                70,
                                (flags & ~48).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            ),
                        },
                        RecordGroups,
                        false
                    );
                }
            }
        }

        // The groups a record of a table starts with, in the order AutoCAD writes them.
        private static readonly IReadOnlyList<int> RecordGroups = Array.AsReadOnly(new[] { 100, 100, 2, 70 });

        /// <summary>
        /// The records an external reference brought into this drawing, named after it with a |, taken as binding takes them:
        /// renamed in their places to the names the map gives their own, or, inserted, to their own, those this drawing has a
        /// record of already taken out and what drew by them drawing by that record; a layer's
        /// <c>AcXRefLayerPropertyOverride</c> data taken out; and the blocks named after it taken out, to come again.
        /// </summary>
        private void TakeDependents(
            string name,
            bool insertBind,
            Dictionary<string, Dictionary<string, string>> renamed
        )
        {
            string prefix = name + "|";

            foreach (string table in DependentTables)
            {
                Dictionary<string, string> theirs = renamed[table];
                var given = new HashSet<string>(theirs.Values, StringComparer.OrdinalIgnoreCase);
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var dropped = new List<DxfItem>();
                var kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                DxfSymbolTable ours = Table(table);

                foreach (DxfItem item in File.TableItems(table))
                {
                    string old = DxfReader.NameOf(File.ValueOf(item, 2) ?? string.Empty);

                    if (!IsBroughtBy(item, prefix) || map.ContainsKey(old))
                    {
                        continue;
                    }

                    string own = old.Substring(prefix.Length);
                    string to =
                        insertBind ? own
                        : theirs.TryGetValue(own, out string bound) ? bound
                        : BoundName(name, own, ours, null, given);
                    map[old] = to;

                    if (insertBind && ours.Has(to))
                    {
                        dropped.Add(item);
                    }
                    else
                    {
                        kept[old] = to;
                    }
                }

                if (map.Count == 0)
                {
                    continue;
                }

                foreach (DxfItem item in dropped)
                {
                    string handle = item.Handle;
                    File.RemoveTableRecord(item, table);

                    if (table == "DIMSTYLE")
                    {
                        DxfDimStyleTable.ListHandle(File, handle, false);
                    }
                }

                RenameRecords(File, table, kept);
                RenameDependentReferences(table, map, kept.Values);

                if (table == "DIMSTYLE")
                {
                    ListBound(kept.Values);
                }
            }

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                if (block.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !block.IsLayout)
                {
                    block.Remove();
                }
            }
        }

        /// <summary>
        /// Binds named symbols an external reference brought, as AutoCAD's XBIND binds them: each record of the table renamed in its
        /// place with every | of its name made <c>$0$</c>, the number raised past a name the table has (the layer
        /// <c>GRID|WALL</c> becomes <c>GRID$0$WALL</c>, or <c>GRID$1$WALL</c> where that is taken), no longer of a reference, a
        /// layer's <c>AcXRefLayerPropertyOverride</c> data taken out, and what drew by a layer or a linetype drawing by its new
        /// name. A name the table has no record of, or whose record is no reference's, is left out.
        /// </summary>
        /// <param name="table">The table: LAYER, LTYPE, STYLE or DIMSTYLE.</param>
        /// <param name="names">The names of the records, with their |.</param>
        /// <returns>How many records were bound.</returns>
        internal int BindDependentSymbols(string table, IReadOnlyList<string> names)
        {
            DxfSymbolTable ours = Table(table);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string old in names)
            {
                if (!ours.Has(old) || old.IndexOf('|') < 0 || map.ContainsKey(old))
                {
                    continue;
                }

                for (int i = 0; ; i++)
                {
                    string name = old.Replace(
                        "|",
                        "$" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "$"
                    );

                    if (!ours.Has(name) && given.Add(name))
                    {
                        map[old] = name;
                        break;
                    }
                }
            }

            if (map.Count == 0)
            {
                return 0;
            }

            RenameRecords(File, table, map);
            RenameDependentReferences(table, map, map.Values);

            if (string.Equals(table, "DIMSTYLE", StringComparison.OrdinalIgnoreCase))
            {
                ListBound(map.Values);
            }

            return map.Count;
        }

        /// <summary>Updates entity, object and header references after dependent records of a table were renamed or merged.</summary>
        private void RenameDependentReferences(
            string table,
            Dictionary<string, string> map,
            IEnumerable<string> keptLayers
        )
        {
            if (table == "LAYER")
            {
                File.Rename(
                    new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" },
                    (type, code) => code == 8 && type != "XRECORD",
                    1003,
                    map
                );

                foreach (string layer in keptLayers)
                {
                    if (LayerTable.Has(layer) && LayerTable[layer].GetXDataForApplication(XrefOverrides) != null)
                    {
                        LayerTable[layer].XData = new[] { new DxfTypedValue(1001, XrefOverrides) };
                    }
                }
            }
            else if (table == "LTYPE")
            {
                File.Rename(new[] { "TABLES", "ENTITIES", "BLOCKS", "OBJECTS" }, NamesLinetype, -1, map);
            }
            else if (table == "STYLE")
            {
                File.Rename(new[] { "ENTITIES", "BLOCKS", "OBJECTS" }, DxfTextStyleTableRecord.NamesStyle, -1, map);
                RenameHeaderReference("$TEXTSTYLE", 7, map);
                RenameHeaderReference("$DIMTXSTY", 7, map);
            }
            else if (table == "DIMSTYLE")
            {
                File.Rename(new[] { "ENTITIES", "BLOCKS" }, DxfDimStyleTableRecord.NamesDimStyle, -1, map);
                RenameHeaderReference("$DIMSTYLE", 2, map);
            }
        }

        private void RenameHeaderReference(string variable, int code, Dictionary<string, string> map)
        {
            string current = Name(variable, code, string.Empty);

            if (current.Length > 0 && map.TryGetValue(current, out string renamed))
            {
                File.SetHeader(variable, new[] { new DxfTypedValue(code, renamed) });
            }
        }

        // The application whose extended data says which properties of a layer of an external reference the drawing changed.
        private const string XrefOverrides = "AcXRefLayerPropertyOverride";

        /// <summary>The table of this drawing a table of names is.</summary>
        private DxfSymbolTable Table(string table) =>
            table == "LAYER" ? LayerTable
            : table == "LTYPE" ? LinetypeTable
            : table == "STYLE" ? (DxfSymbolTable)TextStyleTable
            : DimStyleTable;

        /// <summary>Adds the block of an external reference, its BLOCK's flags those given, as <see cref="AttachXref"/> says.</summary>
        private DxfBlockTableRecord Xref(string fileName, string blockName, int flags)
        {
            if (fileName == null)
            {
                throw new ArgumentNullException(nameof(fileName));
            }

            if (blockName == null)
            {
                throw new ArgumentNullException(nameof(blockName));
            }

            if (fileName.Trim().Length == 0 || fileName.IndexOf('\n') >= 0 || fileName.IndexOf('\r') >= 0)
            {
                throw new ArgumentException(
                    "The path of an external reference is given, on one line: '" + fileName + "' is not one.",
                    nameof(fileName)
                );
            }

            DxfSymbolTable.CheckName(blockName, nameof(blockName));

            if (BlockTable.Has(blockName))
            {
                throw new ArgumentException(
                    "The drawing has a block named " + blockName + " already, letters of either case the same.",
                    nameof(blockName)
                );
            }

            var block = new DxfBlockTableRecord
            {
                Name = blockName,
                MadeFlags = flags,
                MadePath = fileName,
            };
            BlockTable.Add(block);
            GeometryHelperLog.Info(
                "DxfDatabase: the drawing "
                    + fileName
                    + " was "
                    + (flags == 4 ? "attached" : "overlaid")
                    + " as the external reference "
                    + blockName
                    + "."
            );
            return block;
        }
    }
}
