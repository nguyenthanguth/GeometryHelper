using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    // Recovering a damaged DWG, as AutoCAD's RECOVER opens one. Open stays as strict as it is.
    public static partial class DwgReader
    {
        /// <summary>
        /// Opens a damaged DWG file from a path, as AutoCAD's RECOVER opens one: what can be read of it, repaired, with a
        /// report of what was found and done. A sound file is opened as <see cref="Open(string)"/> opens it and audited, with
        /// an empty report.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, or not one object of the drawing can be read.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read, or is protected by a password.</exception>
        /// <remarks>
        /// <para>
        /// A file the strict reader reads whole is opened as it opens it. Else it is taken apart as far as it can be: a wrong
        /// check sum is reported and read past, and a data page of R2007 with a few wrong bytes is mended by its parity; a
        /// header or a map of the file that is lost is read from its copy, or replaced by a walk over the pages and the
        /// objects, each of which says what it is and ends with its check sum; an object that cannot be read is left out and
        /// named by handle and kind; a table, model space, paper space, a layout or the named object dictionary that is lost
        /// is made anew. What was read is then repaired and audited as
        /// <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/> repairs a DXF. Whatever was passed over stands in
        /// the report.
        /// </para>
        /// </remarks>
        public static DxfDatabase Recover(string path, out DxfRepairReport report) =>
            Recover(path, null, CancellationToken.None, out report);

        /// <summary>
        /// Opens a damaged DWG file from a path as <see cref="Recover(string, out DxfRepairReport)"/> does, telling how far it
        /// has got and giving it up when a token says so.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="progress">
        /// Told how far the recovery has got, a share from 0 to 1 in thousandths, never going back, and 1 once the drawing is
        /// recovered; null tells no one. It is told one call at a time, not always on the thread of the call: the objects of
        /// a large file are read on several threads, each of which tells. What it throws comes out of the call, which then
        /// gives no drawing.
        /// </param>
        /// <param name="stop">
        /// What stops the recovery. It is looked at as the file is unpacked, read, repaired and audited; a stopped recovery
        /// gives no drawing.
        /// </param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, or not one object of the drawing can be read.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read, or is protected by a password.</exception>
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
            byte[] file = File.ReadAllBytes(path);
            string source = "'" + Path.GetFileName(path) + "'";
            return Recover(file, source, null, progress, stop, out report);
        }

        /// <summary>
        /// Opens a damaged DWG file from a stream, from where the stream stands to its end, as
        /// <see cref="Recover(string, out DxfRepairReport)"/> opens one from a path.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, or not one object of the drawing can be read.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read, or is protected by a password.</exception>
        public static DxfDatabase Recover(Stream stream, out DxfRepairReport report) =>
            Recover(BytesOf(stream), "a stream", null, default, out report);

        /// <summary>
        /// Opens a damaged DWG file from a stream as <see cref="Recover(Stream, out DxfRepairReport)"/> does, telling how far
        /// it has got and giving it up when a token says so, as
        /// <see cref="Recover(string, IProgress{double}, CancellationToken, out DxfRepairReport)"/> does.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="progress">Told how far the recovery has got, a share from 0 to 1; null tells no one.</param>
        /// <param name="stop">What stops the recovery; a stopped one gives no drawing.</param>
        /// <param name="report">What was found wrong and what was done, in the order it was found.</param>
        /// <returns>The drawing; never null. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, or not one object of the drawing can be read.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read, or is protected by a password.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the drawing is recovered.</exception>
        public static DxfDatabase Recover(
            Stream stream,
            IProgress<double> progress,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            stop.ThrowIfCancellationRequested();
            return Recover(BytesOf(stream), "a stream", null, progress, stop, out report);
        }

        /// <summary>
        /// Recovers a DWG as <see cref="Recover(string, out DxfRepairReport)"/> does, reading it with
        /// <paramref name="options"/> and giving it up with an <see cref="OperationCanceledException"/> when the token says so.
        /// </summary>
        internal static DxfDatabase Recover(
            byte[] file,
            string source,
            DxfReadOptions options,
            CancellationToken stop,
            out DxfRepairReport report
        ) => Recover(file, source, options, null, stop, out report);

        /// <summary>
        /// As <see cref="Recover(byte[], string, DxfReadOptions, CancellationToken, out DxfRepairReport)"/>, telling how far
        /// it has got.
        /// </summary>
        internal static DxfDatabase Recover(
            byte[] file,
            string source,
            DxfReadOptions options,
            IProgress<double> progress,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            stop.ThrowIfCancellationRequested();
            ProgressSteps steps = ProgressSteps.Of(progress, stop);

            try
            {
                DxfDatabase database = RecoverStepped(file, source, options, steps, stop, out report);
                steps?.Rethrow();
                return database;
            }
            catch (OperationCanceledException)
            {
                steps?.Rethrow();
                throw;
            }
        }

        private static DxfDatabase RecoverStepped(
            byte[] file,
            string source,
            DxfReadOptions options,
            ProgressSteps steps,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            try
            {
                DxfDatabase sound = Sound(file, options, steps, stop, out report);

                if (sound != null)
                {
                    return sound;
                }
            }
            catch (Exception fault)
                when (!(fault is NotSupportedException)
                    && !(fault is OutOfMemoryException)
                    && !(fault is OperationCanceledException)
                )
            {
                GeometryHelperLog.Info("DwgReader: " + source + " is damaged: " + fault.Message);
            }

            try
            {
                // What the strict reading told stays told: the salvage goes on from there.
                steps?.Rest();
                steps?.Stage(0.0, 0.1);
                var log = new DwgSalvage(stop) { Steps = steps };
                DwgContainer container = DwgContainer.Salvage(file, log);
                container.TakeHeader(log);
                double from = steps?.Told ?? 0.0;
                steps?.Within(from, from + (1.0 - from) * 0.4);
                byte[] dxf = DwgTranscoder.Recovered(
                    container,
                    log,
                    stop,
                    out int length,
                    out DxfColor currentColor,
                    out HashSet<ulong> skippedHandles,
                    out List<DwgRawObject> rawObjects,
                    out IReadOnlyDictionary<string, int> brokenObjects,
                    out IReadOnlyList<Dxf.DxfUnread> unread,
                    out int isolines,
                    out Dictionary<ulong, DwgMTextSize> textSizes,
                    options?.SupportFolders,
                    steps
                );
                stop.ThrowIfCancellationRequested();
                DxfDatabase database = DxfDatabase.RecoverText(
                    dxf,
                    length,
                    source,
                    log.Repairs,
                    true,
                    recovered =>
                    {
                        stop.ThrowIfCancellationRequested();
                        Carry(
                            recovered,
                            currentColor,
                            skippedHandles,
                            rawObjects,
                            brokenObjects,
                            unread,
                            isolines,
                            textSizes
                        );
                        KeepTheStandardRecords(recovered, log);
                        ForgetTheLines(log);
                    },
                    out report,
                    steps
                );
                stop.ThrowIfCancellationRequested();

                // After the audit, which takes out of the dictionary the layouts that are not there.
                MakeTheLayoutsLost(database, log);
                report = new DxfRepairReport(log.Repairs);
                database.TakeUnread(report);
                return database;
            }
            catch (Exception fault)
                when (!(fault is FormatException)
                    && !(fault is NotSupportedException)
                    && !(fault is OutOfMemoryException)
                    && !(fault is OperationCanceledException)
                )
            {
                throw new FormatException("The DWG file is broken beyond recovery: " + fault.Message, fault);
            }
        }

        // The drawing of a file the strict reader reads with every object, audited; null where an object of it is broken.
        private static DxfDatabase Sound(
            byte[] file,
            DxfReadOptions options,
            ProgressSteps steps,
            CancellationToken stop,
            out DxfRepairReport report
        )
        {
            report = null;
            steps?.Within(0.0, 0.5);
            steps?.Stage(0.0, 0.05);
            DwgContainer container = DwgContainer.Read(file, stop);
            byte[] dxf = DwgTranscoder.Recovered(
                container,
                null,
                stop,
                out int length,
                out DxfColor currentColor,
                out HashSet<ulong> skippedHandles,
                out List<DwgRawObject> rawObjects,
                out IReadOnlyDictionary<string, int> brokenObjects,
                out IReadOnlyList<Dxf.DxfUnread> unread,
                out int isolines,
                out Dictionary<ulong, DwgMTextSize> textSizes,
                options?.SupportFolders,
                steps
            );

            if (brokenObjects.Count > 0)
            {
                return null;
            }

            steps?.Within(0.5, 0.65);
            steps?.Stage(0.0, 1.0);
            DxfDatabase database = DxfDatabase.OpenDwg(dxf, length, stop);
            Carry(database, currentColor, skippedHandles, rawObjects, brokenObjects, unread, isolines, textSizes);
            var log = new DwgSalvage(stop);

            if (DwgContainer.IsShorterThanItSays(file))
            {
                log.CutShort("The file ends before the copy of its header: it was cut short, all of the drawing read.");
            }

            foreach (string name in container.PassedOver ?? new List<string>())
            {
                log.Lost("The section " + name + " is broken and was passed over.");
            }

            steps?.Within(0.65, 1.0);
            database.AuditObjects(true, log.Repairs, steps);
            report = new DxfRepairReport(log.Repairs);
            database.TakeUnread(report);
            steps?.Check();
            steps?.Done();
            return database;
        }

        // A layout for model space and for each block of paper space that no layout has, the lowest tabs and names free.
        private static void MakeTheLayoutsLost(DxfDatabase database, DwgSalvage log)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tabs = new HashSet<int>();

            // An entry that names a layout the file has not: an object of a lost class is kept as bytes, not as a layout.
            DxfDBDictionary layouts = database.LayoutDictionary;

            if (layouts != null)
            {
                foreach (string name in layouts.Where(e => !(e.Value is DxfLayout)).Select(e => e.Key).ToList())
                {
                    layouts.Remove(name);
                }
            }

            foreach (DxfLayout layout in database.Layouts)
            {
                taken.Add(layout.BlockTableRecord?.Name ?? string.Empty);
                tabs.Add(layout.TabOrder);
            }

            var lost = new List<KeyValuePair<long, DxfBlockTableRecord>>();

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                string name = block.Name ?? string.Empty;
                long order = TabOfSpace(name);

                if (order >= 0 && !taken.Contains(name))
                {
                    lost.Add(new KeyValuePair<long, DxfBlockTableRecord>(order, block));
                }
            }

            if (lost.Count == 0 || database.NamedObjectsDictionary == null)
            {
                return;
            }

            if (database.LayoutDictionary == null)
            {
                database.NamedObjectsDictionary.SetAt("ACAD_LAYOUT", new DxfDBDictionary());
            }

            // Model, then *Paper_Space, then those with a number.
            lost.Sort(
                (a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value.Name, b.Value.Name)
            );

            foreach (KeyValuePair<long, DxfBlockTableRecord> one in lost)
            {
                string name = "Model";
                int tab = 0;

                if (one.Key > 0)
                {
                    for (tab = 1; tabs.Contains(tab); tab++) { }

                    int number = 1;

                    do
                    {
                        name = "Layout" + number++.ToString(CultureInfo.InvariantCulture);
                    } while (database.LayoutDictionary.Contains(name));
                }
                else if (database.LayoutDictionary.Contains(name))
                {
                    continue;
                }

                tabs.Add(tab);
                new DxfLayout { LayoutName = name }.AddForRecovery(database, one.Value, tab);
                log.Rebuilt(
                    "The layout "
                        + name
                        + " of the block "
                        + one.Value.Name
                        + " was lost and was made anew, its page setup that of a new layout."
                );
            }
        }

        // 0 for model space, 1 for *Paper_Space, 2 and on for those with a number; -1 for a block that is no space.
        private static long TabOfSpace(string name)
        {
            if (string.Equals(name, DxfBlockTableRecord.ModelSpace, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (!name.StartsWith(DxfBlockTableRecord.PaperSpace, StringComparison.OrdinalIgnoreCase))
            {
                return -1;
            }

            string number = name.Substring(DxfBlockTableRecord.PaperSpace.Length);

            if (number.Length == 0)
            {
                return 1;
            }

            return uint.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out uint n) ? 2L + n : -1;
        }

        // Layer 0 and the linetype Continuous, which every drawing has and a damaged one may have lost with its records.
        private static void KeepTheStandardRecords(DxfDatabase database, DwgSalvage log)
        {
            if (!database.LinetypeTable.Has("Continuous"))
            {
                database.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "Continuous" });
                log.Rebuilt("The linetype Continuous was lost and was made anew.");
            }

            if (!database.LayerTable.Has("0"))
            {
                database.LayerTable.Add(new DxfLayerTableRecord { Name = "0" });
                log.Rebuilt("The layer 0 was lost and was made anew.");
            }
        }

        // The repairs found in the DXF made of a DWG say nothing of its lines, which are of no file the user has.
        private static void ForgetTheLines(DwgSalvage log)
        {
            for (int i = 0; i < log.Repairs.Count; i++)
            {
                DxfRepair one = log.Repairs[i];

                if (one.Line > 0)
                {
                    log.Repairs[i] = new DxfRepair(
                        one.Kind,
                        Regex.Replace(one.Message, " on line [0-9]+", string.Empty),
                        0,
                        one.Handle,
                        one.IsFixed,
                        one.Action,
                        one.IsFixable,
                        one.ObjectType,
                        one.EntryName,
                        one.TargetHandle
                    );
                }
            }
        }

        // What a drawing opened from a DWG carries of it beside its DXF.
        private static void Carry(
            DxfDatabase database,
            DxfColor currentColor,
            HashSet<ulong> skippedHandles,
            List<DwgRawObject> rawObjects,
            IReadOnlyDictionary<string, int> brokenObjects,
            IReadOnlyList<DxfUnread> unread,
            int isolines,
            Dictionary<ulong, DwgMTextSize> textSizes
        )
        {
            database.File.CurrentTrueColor = currentColor;
            database.File.SetSkippedHandles(skippedHandles);
            database.File.RawObjects = rawObjects;
            database.File.BrokenObjects = brokenObjects;
            database.File.ReadLosses = unread.Count > 0 ? unread : null;
            database.File.DwgIsolines = isolines;
            database.File.MTextSizes = textSizes;
            DwgMTextSize.Keep(database, textSizes);
            database.File.FromDwg = true;
        }
    }
}
