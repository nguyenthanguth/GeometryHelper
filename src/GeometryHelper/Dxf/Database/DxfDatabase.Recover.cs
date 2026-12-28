using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // Repairing a drawing, as AutoCAD's RECOVER opens a damaged file and its AUDIT checks an open drawing.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Opens a damaged DXF file from a path, as AutoCAD's RECOVER opens one: what can be read of it, repaired, with a report
        /// of what was found and done. A sound file is opened as <see cref="Open(string)"/> opens it, every byte kept, with an
        /// empty report.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="FormatException">Thrown for a binary DXF, which is not damaged but not read: save it as an ASCII DXF.</exception>
        /// <remarks>
        /// <para>
        /// The file is read as pairs of lines whatever is wrong with them, then put right where it can be, in the order of
        /// <see cref="DxfRepairKind"/>: a line that is not a group code left out; a file cut short closed with its ENDSEC and
        /// EOF; the sections closed and put in order, ENTITIES added where there is none; the text of a file of R2007 or later
        /// that is not UTF-8 read in its code page; a number that is no number given the number it begins with, or nought; an
        /// entity with a number that is not finite left out; the counts of a LWPOLYLINE and a HATCH set to their parts; a handle
        /// two records have, or one missing, given a new one; an owner that names nothing pointed at the block, table or
        /// polyline the record stands in; an ENDBLK, a SEQEND and <c>$HANDSEED</c> written where missing. The file so written
        /// is then opened, and audited as <see cref="Audit(bool)"/> audits it, fixing: layers, linetypes, text styles and dimension
        /// styles the entities name and the tables lack are added; a broken or dangling entry of a dictionary (including a
        /// pointer to a handle no live record holds) is taken out; the INSERT that closes a loop of blocks that insert themselves
        /// is replaced by a text, as <see cref="Audit(bool)"/> does. An XRECORD or a dictionary whose owner no record has is given to
        /// the dictionary that lists it, or, where nothing does, left out with what it owns. An INSERT of a block not defined, an entity of a type
        /// unknown, a missing TABLES, BLOCKS or OBJECTS section are reported and left as they are.
        /// </para>
        /// <para>
        /// Put right too is what AutoCAD's AUDIT would find in the drawing read: a handle of extended data that names nothing
        /// is set to nought, an owner that is none is the dictionary or table that holds the record, a HATCH that follows an
        /// object that is not there is made not associative, a node of an evaluation graph given twice is kept once, and a
        /// second ENDBLK or a vertex or attribute of no entity is left out. What was fixed or lost is listed by
        /// <see cref="Unread"/> too.
        /// </para>
        /// <para>
        /// A drawing of R2018 of 12 INSERTs, a hatch, two polylines, a text, a dimension and three lines, cut off after the code
        /// of the first point of its last line, opens with every entity but that line whole, the line read with no point, and a
        /// report of 3 errors found, 2 fixed: the code with no value left out, the file closed with its ENDSEC and EOF, and its
        /// OBJECTS section, lost with the cut, reported. It saves as a file <see cref="Open(Stream)"/> opens. Where what was
        /// repaired still cannot be read, its entities alone are kept, and failing that the drawing is empty; both are said in
        /// the report (<see cref="DxfRepairKind.Unreadable"/>).
        /// </para>
        /// </remarks>
        public static DxfDatabase Recover(string path, out DxfRepairReport report) =>
            Recover(path, null, CancellationToken.None, out report);

        /// <summary>
        /// Opens a damaged DXF file from a path as <see cref="Recover(string, out DxfRepairReport)"/> does, telling how far it
        /// has got and giving it up when a token says so.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="progress">
        /// Told how far the recovery has got, a share from 0 to 1 in thousandths, never going back, and 1 once the drawing is
        /// recovered; on the thread of the call; null tells no one. What it throws comes out of the call, which then gives no
        /// drawing.
        /// </param>
        /// <param name="stop">
        /// What stops the recovery. It is looked at as the file is read, repaired, opened and audited, so that a file of
        /// 1 000 000 entities is given up within 0.25 s; a stopped recovery gives no drawing.
        /// </param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="FormatException">Thrown for a binary DXF.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the drawing is recovered.</exception>
        public static DxfDatabase Recover(
            string path,
            IProgress<double> progress,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            stop.ThrowIfCancellationRequested();
            byte[] bytes = System.IO.File.ReadAllBytes(path);
            DxfDatabase database = Recover(
                bytes,
                bytes.Length,
                "'" + Path.GetFileName(path) + "'",
                ProgressSteps.Of(progress, stop),
                out report
            );
            database._filename = database._originalFileName = Path.GetFullPath(path);
            return database;
        }

        /// <summary>
        /// Opens a damaged DXF file from a stream, from where the stream stands to its end, as
        /// <see cref="Recover(string, out DxfRepairReport)"/> opens one from a path.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown for a binary DXF.</exception>
        public static DxfDatabase Recover(Stream stream, out DxfRepairReport report) =>
            Recover(stream, null, CancellationToken.None, out report);

        /// <summary>
        /// Opens a damaged DXF file from a stream as <see cref="Recover(Stream, out DxfRepairReport)"/> does, telling how far
        /// it has got and giving it up when a token says so, as
        /// <see cref="Recover(string, IProgress{double}, CancellationToken, out DxfRepairReport)"/> does.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="progress">Told how far the recovery has got, a share from 0 to 1; null tells no one.</param>
        /// <param name="stop">What stops the recovery; a stopped one gives no drawing.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown for a binary DXF.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the drawing is recovered.</exception>
        public static DxfDatabase Recover(
            Stream stream,
            IProgress<double> progress,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            stop.ThrowIfCancellationRequested();
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            ProgressSteps steps = ProgressSteps.Of(progress, stop);
            return Recover(copy.GetBuffer(), (int)copy.Length, "a stream", steps, out report);
        }

        /// <summary>
        /// Checks the drawing for errors, as AutoCAD's AUDIT does, and fixes those it can where asked; the report says what was
        /// found and what was fixed. A sound drawing gives an empty report.
        /// </summary>
        /// <param name="fix">Whether to fix what can be fixed in the drawing as it stands, as AUDIT's answer Yes.</param>
        /// <returns>What was found, each fixed or not.</returns>
        /// <remarks>
        /// <para>
        /// Fixed where asked: a handle two records have or one missing is given a new one, an owner that names nothing is
        /// pointed at the block, table or polyline the record stands in, and a <c>$HANDSEED</c> too low or missing is raised
        /// above every handle; a layer, linetype, text style or dimension style an entity names that its table lacks is added
        /// with the defaults (a linetype drawn solid); a number of an entity's own record that is no number is given the number
        /// it begins with, or nought, and the count of a LWPOLYLINE's vertices or a HATCH's boundary paths set to their number;
        /// an entity with a number that is not finite is erased (counted in <see cref="DxfRepairReport.ErasedCount"/>); a broken
        /// or dangling entry of a dictionary (a name with no pointer, a pointer with no name, one that is not a handle, or one
        /// pointing at a handle no live record holds — while treating unread DWG object types left out by
        /// <see cref="Dwg.DwgReader"/> as live) is taken out. A drawing whose line 0 to 100 stands on the layer WALLS, which
        /// its layer table does not list, gives one error, and fixed, the layer WALLS of colour 7 and the linetype Continuous.
        /// </para>
        /// <para>
        /// A block that inserts itself, directly or through other blocks (<see cref="DxfRepairKind.SelfReferencingBlock"/>), is
        /// walked as AUDIT walks it: each block in the order of the table, along its INSERTs in the order they stand. Without
        /// fixing, a walk stops at the first loop it meets, so each block that reaches a loop gives one finding; fixing, the
        /// INSERT that closes the loop is replaced by a text <c>Circular block ref "A"</c> at the origin (handle, layer and look
        /// kept) and the walk goes on. Blocks <c>A</c> and <c>B</c> inserting each other give two findings (<c>A, B, A</c> and
        /// <c>B, A, B</c>) not fixed, and one (<c>A, B, A</c>, the INSERT in <c>B</c> replaced) fixed.
        /// </para>
        /// <para>
        /// Found and not fixed here: an INSERT of a block not defined, an entity of a type neither AutoCAD's own nor named in
        /// the CLASSES section, and an orphan object whose owner names nothing with no container to point it at, all kept; and
        /// what the file itself would need written again, such as sections out of order, missing ENDBLK/SEQEND records, or a
        /// number of a vertex or an attribute that is no number, which <see cref="Recover(string, out DxfRepairReport)"/> fixes
        /// as it reads the saved drawing again.
        /// </para>
        /// <para>
        /// A record given a new handle is found by it afterwards, by <see cref="GetObject"/> and
        /// <see cref="TryGetObject"/>, in the drawing the audit was run on.
        /// </para>
        /// </remarks>
        public DxfRepairReport Audit(bool fix) => Audit(fix, null, CancellationToken.None);

        /// <summary>
        /// Checks the drawing as <see cref="Audit(bool)"/> does, telling how far it has got and giving it up when a token says
        /// so.
        /// </summary>
        /// <param name="fix">Whether to fix what can be fixed in the drawing as it stands, as AUDIT's answer Yes.</param>
        /// <param name="progress">
        /// Told how far the audit has got, a share from 0 to 1 in thousandths, never going back, and 1 once it has ended; on
        /// the thread of the call; null tells no one. It may read the drawing but must not change it. What it throws comes out
        /// of the call: before the first change the audit gives up and the drawing is as it was, after it the audit ends first,
        /// so that the drawing is never half fixed; either way the callback is not called again.
        /// </param>
        /// <param name="stop">
        /// What stops the audit. It is looked at while the drawing is read and searched, so that a drawing of 1 000 000
        /// entities is given up within 0.25 s; not once the drawing is being changed, which is then done to the end.
        /// </param>
        /// <returns>What was found, each fixed or not, as <see cref="Audit(bool)"/> gives it.</returns>
        /// <remarks>
        /// <para>
        /// A stopped audit leaves the drawing as it was: it saves byte for byte as before the call, fixing or not. An audit
        /// that fixes looks at the token a last time before its first change, after which it cannot be stopped and goes on
        /// telling how far it is; what is left then grows with what is wrong, and with the named objects where something is.
        /// </para>
        /// </remarks>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before anything was changed.</exception>
        public DxfRepairReport Audit(bool fix, IProgress<double> progress, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            ProgressSteps steps = ProgressSteps.Of(progress, stop);

            try
            {
                DxfRepairReport report = AuditStepped(fix, steps, stop);
                steps?.Rethrow();
                return report;
            }
            catch (OperationCanceledException)
            {
                steps?.Rethrow();
                throw;
            }
        }

        private DxfRepairReport AuditStepped(bool fix, ProgressSteps steps, CancellationToken stop)
        {
            var repairs = new List<DxfRepair>();
            DxfRecovery recovery;

            using (var saved = new MemoryStream())
            {
                File.Save(stop.CanBeCanceled ? new Stopping(saved, stop) : (Stream)saved);
                steps?.Within(0.05, 0.5);
                recovery = DxfRecovery.RunAudit(
                    saved.GetBuffer(),
                    (int)saved.Length,
                    fix,
                    repairs,
                    File.SkippedHandles,
                    steps
                );
            }

            steps?.Within(0.5, 0.95);
            AuditFound found = FindInEntities(steps);
            bool edited = fix && (recovery.RecordEdits.Count > 0 || recovery.NewHandseed != 0);

            if (edited)
            {
                steps?.Commit();
                recovery.NotFixed(
                    File.ApplyAuditRepairs(recovery.RecordEdits, recovery.NewHandseed, recovery.MaxHandle)
                );
                RefreshTableHeaders();
                ForgetHandles();
            }

            steps?.Within(0.95, 1.0);
            ReportObjects(found, edited, fix, repairs, steps, true);
            steps?.Done();
            var report = new DxfRepairReport(repairs);
            Said("audited" + (fix ? " and fixed" : string.Empty), report);
            return report;
        }

        /// <summary>
        /// Gives the later records of a handle given to more than one a new handle, as
        /// <see cref="DxfFile.RenumberHandlesGivenTwice"/> does, and says so in <see cref="Warnings"/>. For the presenter,
        /// which calls it on a drawing it has just opened: AutoCAD 2021 refuses the file, and two entities of one handle are
        /// drawn as one. Nothing is changed of a drawing with no handle given twice.
        /// </summary>
        /// <returns>Whether any record was given a new handle.</returns>
        internal bool RenumberHandlesGivenTwice()
        {
            if (!File.RenumberHandlesGivenTwice())
            {
                return false;
            }

            // A block record given again was taken out of the file: the table is read again.
            _blockTable.Reread();
            RefreshTableHeaders();
            ForgetHandles();
            return true;
        }

        /// <summary>
        /// Forgets the entities and the blocks found by handle, to be found again when next asked for: an audit that fixes has
        /// given records other handles, which a lookup made before it would not find.
        /// </summary>
        private void ForgetHandles()
        {
            lock (_entitiesMade)
            {
                _entities = null;
            }

            _blockTable.HandlesChanged();
        }

        private void RefreshTableHeaders()
        {
            DxfSymbolTable[] symbolTables =
            {
                _blockTable,
                _layerTable,
                _linetypeTable,
                _textStyleTable,
                _dimStyleTable,
                _ucsTable,
                _viewTable,
                _viewportTable,
            };

            foreach (DxfSymbolTable table in symbolTables)
            {
                table?.Item?.Changed(table.Item.Type);
            }
        }

        private static DxfDatabase Recover(
            byte[] bytes,
            int length,
            string source,
            ProgressSteps steps,
            out DxfRepairReport report
        )
        {
            const string Binary = "AutoCAD Binary DXF";

            if (length >= Binary.Length && System.Text.Encoding.ASCII.GetString(bytes, 0, Binary.Length) == Binary)
            {
                throw new FormatException(
                    "This is a binary DXF, which is not read: save the drawing as an ASCII DXF and read that."
                );
            }

            try
            {
                DxfDatabase database = RecoverText(
                    bytes,
                    length,
                    source,
                    new List<DxfRepair>(),
                    false,
                    null,
                    out report,
                    steps
                );
                steps?.Rethrow();
                return database;
            }
            catch (OperationCanceledException)
            {
                steps?.Rethrow();
                throw;
            }
        }

        /// <summary>
        /// The drawing of the text of a DXF, repaired and audited, what is found added after <paramref name="repairs"/>: a
        /// damaged DXF, or, <paramref name="ofDwg"/>, the DXF made of what was read of a damaged DWG.
        /// </summary>
        internal static DxfDatabase RecoverText(
            byte[] bytes,
            int length,
            string source,
            List<DxfRepair> repairs,
            bool ofDwg,
            Action<DxfDatabase> prepare,
            out DxfRepairReport report,
            ProgressSteps steps = null
        )
        {
            // A DWG's recovery has told part of the whole already.
            steps?.Rest();
            double from = steps?.Told ?? 0.0;
            double Share(double of) => from + (1.0 - from) * of;

            steps?.Within(from, Share(0.45));
            DxfRecovery recovery = DxfRecovery.Run(bytes, length, true, true, repairs, steps);
            steps?.Within(Share(0.45), Share(0.55));
            steps?.Stage(0.0, 1.0);
            DxfDatabase database = Repaired(recovery, source, ofDwg, repairs, steps?.Stop ?? default);
            prepare?.Invoke(database);
            steps?.Within(Share(0.55), 1.0);

            try
            {
                database.AuditObjects(true, repairs, steps);
                steps?.Check();
                database.MendOrphans(repairs, steps);
            }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is OperationCanceledException))
            {
                GeometryHelperLog.Warn("DxfDatabase: the audit of " + source + " stopped.", e);
                repairs.Add(
                    new DxfRepair(
                        DxfRepairKind.Unreadable,
                        "The audit of the recovered drawing stopped: " + e.Message,
                        0,
                        null,
                        false,
                        DxfRepairAction.Reported,
                        false
                    )
                );
            }

            report = new DxfRepairReport(repairs);
            database.TakeUnread(report);
            steps?.Check();
            steps?.Done();
            Said("recovered " + source, report);
            return database;
        }

        /// <summary>
        /// The drawing of the repaired bytes; where they still cannot be read, the code page of the header set to ANSI_1252,
        /// then the entities alone, then an empty drawing, each said in the report.
        /// </summary>
        private static DxfDatabase Repaired(
            DxfRecovery recovery,
            string source,
            bool ofDwg,
            List<DxfRepair> repairs,
            CancellationToken stop
        )
        {
            Exception first;

            try
            {
                return new DxfDatabase(
                    DxfFile.Recovered(recovery.Bytes, recovery.Length, source, stop),
                    ofDwg: ofDwg,
                    stop: stop,
                    ofDxf: !ofDwg,
                    asFile: !ofDwg
                );
            }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is OperationCanceledException))
            {
                first = e;
            }

            if (recovery.WithoutCodePage())
            {
                try
                {
                    var database = new DxfDatabase(
                        DxfFile.Recovered(recovery.Bytes, recovery.Length, source, stop),
                        ofDwg: ofDwg,
                        stop: stop,
                        ofDxf: !ofDwg,
                        asFile: !ofDwg
                    );
                    repairs.Add(
                        new DxfRepair(
                            DxfRepairKind.Encoding,
                            "The file could not be read in the code page its header names ("
                                + first.Message
                                + "); it was read as ANSI_1252.",
                            0,
                            null,
                            true,
                            DxfRepairAction.Fixed,
                            true
                        )
                    );
                    return database;
                }
                catch (Exception e) when (!(e is OutOfMemoryException) && !(e is OperationCanceledException)) { }
            }

            try
            {
                byte[] entities = recovery.EntitiesOnly(out int length);
                var database = new DxfDatabase(
                    DxfFile.Recovered(entities, length, source, stop),
                    ofDwg: ofDwg,
                    stop: stop,
                    ofDxf: !ofDwg,
                    asFile: !ofDwg
                );
                repairs.Add(
                    new DxfRepair(
                        DxfRepairKind.Unreadable,
                        "The repaired file could still not be read ("
                            + first.Message
                            + "); only its entities were kept.",
                        0,
                        null,
                        true,
                        DxfRepairAction.Fixed,
                        true
                    )
                );
                return database;
            }
            catch (Exception e) when (!(e is OutOfMemoryException) && !(e is OperationCanceledException))
            {
                repairs.Add(
                    new DxfRepair(
                        DxfRepairKind.Unreadable,
                        "Nothing of the file could be read (" + e.Message + "); the drawing is empty.",
                        0,
                        null,
                        false,
                        DxfRepairAction.Reported,
                        false
                    )
                );
                return new DxfDatabase("AC1015");
            }
        }

        /// <summary>
        /// Audits the objects of the drawing: the numbers of each entity, the names its tables should list, the block of an
        /// INSERT and the type; then the entries of the dictionaries, against the handles of the file. What is fixed is fixed
        /// after every entity was read.
        /// </summary>
        internal void AuditObjects(bool fix, List<DxfRepair> repairs, ProgressSteps steps = null) =>
            ReportObjects(FindInEntities(steps), false, fix, repairs, steps, false);

        // What is wrong with the entities, read and not yet said: the drawing is as it was.
        private sealed class AuditFound
        {
            internal List<Flawed> Entities { get; } = new List<Flawed>();

            internal List<MissingName> Missing { get; } = new List<MissingName>();

            internal List<DxfBlockTableRecord> Holders { get; } = new List<DxfBlockTableRecord>();

            internal List<Tuple<int, DxfBlockReference, string>> Inserts { get; } =
                new List<Tuple<int, DxfBlockReference, string>>();
        }

        // An entity with something to be said of it, but the names it lacks, which are said once for each name.
        private sealed class Flawed
        {
            internal DxfEntity Entity { get; set; }

            internal DxfBlockTableRecord In { get; set; }

            internal DxfFile.Audited Audited { get; set; }

            internal bool NoBlock { get; set; }

            internal bool Unknown { get; set; }
        }

        private AuditFound FindInEntities(ProgressSteps steps)
        {
            var found = new AuditFound();
            HashSet<string> classes = File.ClassNames();
            var tables = new Dictionary<DxfRepairKind, HashSet<string>>
            {
                [DxfRepairKind.MissingLayer] = Names(LayerTable),
                [DxfRepairKind.MissingLinetype] = Names(LinetypeTable),
                [DxfRepairKind.MissingTextStyle] = Names(TextStyleTable),
                [DxfRepairKind.MissingDimStyle] = Names(DimStyleTable),
            };
            HashSet<string> blocks = Names(BlockTable);
            int total = 0;
            int walked = 0;

            if (steps != null)
            {
                // The entities of the spaces, where not made yet, are made here, where the token is looked at as they are.
                steps.Stage(0.0, 0.25);
                File.ReadDrawingAhead(steps.Stop);
                total = File.ModelSpace.Count + File.PaperSpace.Count;

                foreach (DxfFileBlock block in File.Blocks.Values)
                {
                    total += block.Items.Count;
                }

                steps.Check();
                steps.Stage(0.25, 1.0);
            }

            foreach (DxfBlockTableRecord block in BlockTable)
            {
                int holder = -1;

                if (!block.IsLayout)
                {
                    holder = found.Holders.Count;
                    found.Holders.Add(block);
                }

                foreach (DxfEntity entity in block)
                {
                    steps?.At(walked++, total);
                    DxfItem item = entity.Item;
                    DxfFile.Audited audited = File.Audit(item);

                    if (holder >= 0 && audited.Block != null && entity is DxfBlockReference reference)
                    {
                        found.Inserts.Add(Tuple.Create(holder, reference, audited.Block));
                    }

                    Need(found.Missing, tables, DxfRepairKind.MissingLayer, audited.Layer, entity, block);
                    Need(found.Missing, tables, DxfRepairKind.MissingLinetype, audited.Linetype, entity, block);
                    Need(found.Missing, tables, DxfRepairKind.MissingTextStyle, audited.TextStyle, entity, block);
                    Need(found.Missing, tables, DxfRepairKind.MissingDimStyle, audited.DimStyle, entity, block);

                    foreach (KeyValuePair<DxfRepairKind, string> of in audited.OfParts)
                    {
                        Need(found.Missing, tables, of.Key, of.Value, entity, block);
                    }

                    bool noBlock =
                        audited.Block != null && !blocks.Contains(audited.Block) && !BlockTable.Has(audited.Block);
                    bool unknown = !DxfRecovery.IsEntity(item.Type) && !classes.Contains(item.Type);

                    if (audited.Wrong.Count > 0 || noBlock || unknown)
                    {
                        found.Entities.Add(
                            new Flawed
                            {
                                Entity = entity,
                                In = block,
                                Audited = audited,
                                NoBlock = noBlock,
                                Unknown = unknown,
                            }
                        );
                    }
                }
            }

            steps?.Check();
            return found;
        }

        // "LINE 2F in the block Door": an entity as a finding names it, by the handle it has when it is said.
        private static string Named(DxfEntity entity, DxfBlockTableRecord block)
        {
            DxfItem item = entity.Item;
            return item.Type
                + (item.Handle != null ? " " + item.Handle : string.Empty)
                + (block.IsLayout ? string.Empty : " in the block " + block.Name);
        }

        // Says what was found and, where asked, fixes it. reread: the records have been rewritten since they were searched.
        // whole: the audit of an open drawing, which a stop leaves as it was, so that no stop is heard after the first change.
        private void ReportObjects(
            AuditFound found,
            bool reread,
            bool fix,
            List<DxfRepair> repairs,
            ProgressSteps steps,
            bool whole
        )
        {
            var later = new List<Action>();

            foreach (Flawed flawed in found.Entities)
            {
                DxfEntity entity = flawed.Entity;
                DxfItem item = entity.Item;
                DxfFile.Audited audited = reread && flawed.Audited.Wrong.Count > 0 ? File.Audit(item) : flawed.Audited;
                string name = "The " + Named(entity, flawed.In);

                // The values to be set in the record, together: one by one each would write it anew.
                var values = new List<KeyValuePair<int, string>>();

                void SetThem()
                {
                    if (values.Count > 0)
                    {
                        KeyValuePair<int, string>[] set = values.ToArray();
                        later.Add(() => File.SetValuesAtPlaces(item, set));
                        values.Clear();
                    }
                }

                foreach (Tuple<int, int, int, string, DxfRepairKind, string> wrong in audited.Wrong)
                {
                    string where =
                        (wrong.Item1 > 0 ? " has in its " + Ordinal(wrong.Item1) + " vertex or attribute" : " has")
                        + " in its group "
                        + wrong.Item3.ToString(CultureInfo.InvariantCulture);

                    if (wrong.Item5 == DxfRepairKind.NonFiniteNumber)
                    {
                        repairs.Add(
                            new DxfRepair(
                                wrong.Item5,
                                name
                                    + where
                                    + " a number that is not finite, '"
                                    + wrong.Item4.Trim()
                                    + "'"
                                    + (fix ? "; it was erased." : "."),
                                0,
                                item.Handle,
                                fix,
                                fix ? DxfRepairAction.Erased : DxfRepairAction.Reported,
                                true,
                                item.Type
                            )
                        );
                        if (fix)
                        {
                            SetThem();
                            later.Add(entity.Erase);
                        }
                        break;
                    }

                    bool fixable = wrong.Item1 == 0;
                    bool own = fixable && fix;
                    string said =
                        wrong.Item5 == DxfRepairKind.BadNumber
                            ? " no number, '" + wrong.Item4.Trim() + "'"
                            : " the count "
                                + wrong.Item4.Trim()
                                + " of "
                                + wrong.Item6
                                + (wrong.Item5 == DxfRepairKind.WrongLoopCount ? " boundary paths" : " vertices");
                    repairs.Add(
                        new DxfRepair(
                            wrong.Item5,
                            name + where + said + (own ? "; it was set to " + wrong.Item6 + "." : "."),
                            0,
                            item.Handle,
                            own,
                            own ? DxfRepairAction.Fixed : DxfRepairAction.Reported,
                            fixable,
                            item.Type
                        )
                    );

                    if (own)
                    {
                        values.Add(new KeyValuePair<int, string>(wrong.Item2, wrong.Item6));
                    }
                }

                SetThem();

                if (flawed.NoBlock)
                {
                    repairs.Add(
                        new DxfRepair(
                            DxfRepairKind.MissingBlock,
                            name
                                + " places the block "
                                + audited.Block
                                + ", which the drawing does not define; it was kept, drawing nothing.",
                            0,
                            item.Handle,
                            false,
                            DxfRepairAction.Reported,
                            false,
                            item.Type
                        )
                    );
                }

                if (flawed.Unknown)
                {
                    repairs.Add(
                        new DxfRepair(
                            DxfRepairKind.UnknownEntity,
                            name
                                + " is of a type neither AutoCAD's own nor named in the CLASSES section; it was kept as it is.",
                            0,
                            item.Handle,
                            false,
                            DxfRepairAction.Reported,
                            false,
                            item.Type
                        )
                    );
                }
            }

            foreach (MissingName need in found.Missing)
            {
                if (fix && whole)
                {
                    steps?.Commit();
                }

                string fixedBy = fix ? Add(need) : null;
                bool added = fixedBy == string.Empty;
                bool fixable = fix ? added : CanAdd(need);
                repairs.Add(
                    new DxfRepair(
                        need.Kind,
                        "The "
                            + Table(need.Kind)
                            + " "
                            + need.Name
                            + ", named by "
                            + need.Count.ToString(CultureInfo.InvariantCulture)
                            + (need.Count == 1 ? " entity" : " entities")
                            + " (the first: the "
                            + Named(need.First, need.In)
                            + "), is not in its table"
                            + (
                                added ? "; it was added."
                                : fixedBy != null ? "; it could not be added: " + fixedBy
                                : "."
                            ),
                        0,
                        null,
                        added,
                        added ? DxfRepairAction.Fixed : DxfRepairAction.Reported,
                        fixable
                    )
                );
            }

            if (later.Count > 0 && whole)
            {
                steps?.Commit();
            }

            // An audit of an open drawing tells how far its repairs are, which are not stopped.
            if (whole)
            {
                steps?.Stage(0.0, 0.9);
            }

            for (int i = 0; i < later.Count; i++)
            {
                later[i]();
                steps?.Report(i + 1, later.Count);

                // A recovery is given up anywhere; an open drawing's repairs are not.
                if (!whole && (i & 1023) == 0)
                {
                    steps?.Check();
                }
            }

            // The entries of a dictionary come from its last back, and their groups are taken out together: one by one each
            // would write the record anew.
            DxfItem from = null;
            var groups = new List<int>();

            void TakeOut()
            {
                if (groups.Count > 0)
                {
                    File.RemoveGroupsAt(from, groups);
                    groups.Clear();
                }
            }

            foreach (Tuple<DxfItem, int, int, string, string> entry in File.BrokenEntries(steps))
            {
                if (fix && whole)
                {
                    steps?.Commit();
                }

                // A damaged drawing may have no named object dictionary to be found, and its entries are still said.
                DxfDBDictionary named = NamedObjectsDictionary;
                bool ring = entry.Item5 != null && named != null && SameHandle(entry.Item5, named.Handle);
                bool missingTarget =
                    !ring && entry.Item5 != null && DxfRecovery.TryHex(entry.Item5, out ulong pointed) && pointed != 0;
                string said =
                    entry.Item4 == null ? "A pointer " + entry.Item5 + " with no name before it"
                    : entry.Item5 == null ? "The entry " + entry.Item4 + " with no pointer after it"
                    : ring
                        ? "The entry "
                            + entry.Item4
                            + " that points at the named object dictionary, which nothing holds,"
                    : missingTarget
                        ? "The entry "
                            + entry.Item4
                            + " that points at the handle "
                            + entry.Item5
                            + ", which no record has,"
                    : "The entry " + entry.Item4 + " that points at '" + entry.Item5 + "', which is not a handle,";
                repairs.Add(
                    new DxfRepair(
                        DxfRepairKind.BrokenDictionaryEntry,
                        said + " stands in the dictionary " + entry.Item1.Handle + (fix ? "; it was taken out." : "."),
                        0,
                        entry.Item1.Handle,
                        fix,
                        fix ? DxfRepairAction.EntryRemoved : DxfRepairAction.Reported,
                        true,
                        entry.Item1.Type,
                        entry.Item4,
                        entry.Item5
                    )
                );

                if (!whole)
                {
                    steps?.Check();
                }

                if (fix)
                {
                    // Places counted before any of them is taken out hold only for entries further back than the last.
                    if (
                        entry.Item1 != from
                        || (groups.Count > 0 && entry.Item2 + entry.Item3 > groups[groups.Count - 1])
                    )
                    {
                        TakeOut();
                        from = entry.Item1;
                    }

                    for (int i = entry.Item3 - 1; i >= 0; i--)
                    {
                        groups.Add(entry.Item2 + i);
                    }
                }
            }

            TakeOut();
            steps?.Check();
            AuditBlockLoops(found.Holders, found.Inserts, fix, repairs, whole ? steps : null);
        }

        /// <summary>
        /// Audits the blocks for one that inserts itself, directly or through others, as AUDIT's "Blocks are self referencing"
        /// does: one finding for each loop, the path of blocks as it was walked from the block that found it; where fixing, the
        /// INSERT that closes the loop (and the attributes it holds) is replaced by a text <c>Circular block ref "A"</c> at the
        /// origin, as AUDIT does, which keeps the handle, the layer and the look, and the walk goes on.
        /// </summary>
        private void AuditBlockLoops(
            List<DxfBlockTableRecord> blocks,
            List<Tuple<int, DxfBlockReference, string>> inserts,
            bool fix,
            List<DxfRepair> repairs,
            ProgressSteps steps
        )
        {
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < blocks.Count; i++)
            {
                if (!index.ContainsKey(blocks[i].Name))
                {
                    index.Add(blocks[i].Name, i);
                }
            }

            var edges = new List<DxfBlockLoops.Edge>[blocks.Count];

            for (int i = 0; i < edges.Length; i++)
            {
                edges[i] = new List<DxfBlockLoops.Edge>();
            }

            foreach (Tuple<int, DxfBlockReference, string> insert in inserts)
            {
                if (!insert.Item2.IsErased && index.TryGetValue(insert.Item3, out int to))
                {
                    edges[insert.Item1].Add(new DxfBlockLoops.Edge(to, insert.Item2));
                }
            }

            List<DxfBlockLoops.Loop> loops = DxfBlockLoops.Find(edges, fix);

            if (fix && loops.Count > 0)
            {
                steps?.Commit();
            }

            foreach (DxfBlockLoops.Loop loop in loops)
            {
                var path = new List<string>(loop.Path.Count);
                var said = new List<string>(loop.Path.Count - 1);

                foreach (int block in loop.Path)
                {
                    path.Add(blocks[block].Name);
                }

                for (int i = 0; i + 1 < path.Count; i++)
                {
                    said.Add("the block " + path[i] + " inserts the block " + path[i + 1]);
                }

                DxfItem item = loop.Closing.Reference.Item;
                string closing = path[path.Count - 1];
                string made = "Circular block ref \"" + DxfBlockLoops.Said(closing) + "\"";
                repairs.Add(
                    new DxfRepair(
                        DxfRepairKind.SelfReferencingBlock,
                        "Blocks are self referencing: "
                            + string.Join(", ", said)
                            + (
                                fix
                                    ? "; the INSERT"
                                        + (item.Handle != null ? " " + item.Handle : string.Empty)
                                        + " in the block "
                                        + path[path.Count - 2]
                                        + " was replaced by the text "
                                        + made
                                        + "."
                                    : "."
                            ),
                        0,
                        item.Handle,
                        fix,
                        fix ? DxfRepairAction.Fixed : DxfRepairAction.Reported,
                        true,
                        item.Type,
                        null,
                        null,
                        null,
                        path.AsReadOnly()
                    )
                );

                if (fix)
                {
                    File.WriteAsText(
                        item,
                        new DxfText(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 2.5, 0.0, made)
                    );
                }
            }

            if (fix && loops.Count > 0)
            {
                ForgetHandles();
            }
        }

        /// <summary>A name an entity gives that its table lacks: the kind, the name as first written, how many name it, and the first.</summary>
        private sealed class MissingName
        {
            internal DxfRepairKind Kind { get; set; }

            internal string Name { get; set; }

            internal int Count { get; set; }

            internal DxfEntity First { get; set; }

            internal DxfBlockTableRecord In { get; set; }
        }

        private static HashSet<string> Names(DxfSymbolTable table)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfSymbolTableRecord record in table)
            {
                names.Add(record.Name);
            }

            return names;
        }

        private static void Need(
            List<MissingName> missing,
            Dictionary<DxfRepairKind, HashSet<string>> tables,
            DxfRepairKind kind,
            string name,
            DxfEntity entity,
            DxfBlockTableRecord block
        )
        {
            if (
                string.IsNullOrEmpty(name)
                || tables[kind].Contains(name)
                || (
                    kind == DxfRepairKind.MissingLinetype
                    && (
                        string.Equals(name, "BYLAYER", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "BYBLOCK", StringComparison.OrdinalIgnoreCase)
                    )
                )
            )
            {
                return;
            }

            MissingName found = missing.Find(m =>
                m.Kind == kind && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
            );

            if (found == null)
            {
                missing.Add(
                    new MissingName
                    {
                        Kind = kind,
                        Name = name,
                        Count = 1,
                        First = entity,
                        In = block,
                    }
                );
            }
            else
            {
                found.Count++;
            }
        }

        /// <summary>Whether <see cref="Add"/> can add a missing table record without failing name or table validation.</summary>
        private bool CanAdd(MissingName need)
        {
            if (!File.HasTables)
            {
                return false;
            }

            try
            {
                DxfSymbolTable.CheckName(need.Name, nameof(need.Name));
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Adds a record of a name to its table with the defaults; empty where it was added, else why not.</summary>
        private string Add(MissingName need)
        {
            try
            {
                switch (need.Kind)
                {
                    case DxfRepairKind.MissingLayer:
                        LayerTable.Add(new DxfLayerTableRecord { Name = need.Name });
                        break;
                    case DxfRepairKind.MissingLinetype:
                        LinetypeTable.Add(new DxfLinetypeTableRecord { Name = need.Name });
                        break;
                    case DxfRepairKind.MissingTextStyle:
                        TextStyleTable.Add(new DxfTextStyleTableRecord { Name = need.Name });
                        break;
                    default:
                        DimStyleTable.Add(new DxfDimStyleTableRecord { Name = need.Name });
                        break;
                }

                return string.Empty;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return e.Message;
            }
        }

        private static string Table(DxfRepairKind kind) =>
            kind == DxfRepairKind.MissingLayer ? "layer"
            : kind == DxfRepairKind.MissingLinetype ? "linetype"
            : kind == DxfRepairKind.MissingTextStyle ? "text style"
            : "dimension style";

        private static string Ordinal(int number) =>
            number.ToString(CultureInfo.InvariantCulture)
            + (
                number % 100 >= 11 && number % 100 <= 13 ? "th"
                : number % 10 == 1 ? "st"
                : number % 10 == 2 ? "nd"
                : number % 10 == 3 ? "rd"
                : "th"
            );

        /// <summary>One Info line for the call, and one Debug line with every message where there are any.</summary>
        private static void Said(string what, DxfRepairReport report)
        {
            GeometryHelperLog.Info("DxfDatabase: " + what + ": " + report.Summary);

            if (report.Count > 0)
            {
                var lines = new List<string>(report.Count);

                foreach (DxfRepair repair in report.Repairs)
                {
                    lines.Add(repair.Message);
                }

                GeometryHelperLog.Debug("DxfDatabase: " + what + ": " + string.Join(" ", lines));
            }
        }
    }
}
