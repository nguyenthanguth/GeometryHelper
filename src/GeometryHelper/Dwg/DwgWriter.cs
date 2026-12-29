using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// Writes a drawing as a DWG file, the mirror of <see cref="DwgReader"/>: a <see cref="DxfDatabase"/> with every record
    /// it holds, or a <see cref="DxfDocument"/> as the drawing <see cref="DxfWriter"/> makes of its shapes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The drawing is written as its DXF, and each record of that DXF is encoded into the object of the DWG that says the
    /// same, with the handles of the drawing: the header variables, the classes, the nine tables, the blocks, the entities
    /// and the objects. Written are the tables and their records, the blocks, LINE, POINT, CIRCLE, ARC, ELLIPSE, SPLINE,
    /// RAY, XLINE, LWPOLYLINE, the 2D and 3D POLYLINE with their vertices, the polygon and polyface mesh, TEXT, MTEXT,
    /// ATTDEF, INSERT, alone or as an array, with its ATTRIBs, of one line or of several, SOLID, TRACE, 3DFACE, DIMENSION,
    /// ARC_DIMENSION, LARGE_RADIAL_DIMENSION, VIEWPORT, HATCH, LEADER, MULTILEADER, TOLERANCE, MLINE, OLE2FRAME, IMAGE, WIPEOUT, ACAD_TABLE, and REGION, 3DSOLID and BODY
    /// with their ACIS data in the data store of the file, and of the objects DICTIONARY, XRECORD, LAYOUT, GROUP,
    /// MLINESTYLE, MLEADERSTYLE, TABLESTYLE, DBCOLOR, IMAGEDEF, RASTERVARIABLES, WIPEOUTVARIABLES, MATERIAL, VISUALSTYLE
    /// (in the form of each version), the detail and section view styles, the manager of the
    /// persistent names of subentities beside solids, the TABLECONTENT and TABLEGEOMETRY a table keeps for a round trip, the
    /// data of a dynamic block of a linear parameter and a stretch action (from AutoCAD 2007; a block whose graph holds
    /// another expression is written without it),
    /// and the small ones a new drawing holds, so that a new drawing is written whole. A table goes in the form of
    /// R2010: its cells, their overrides and borders, merged ranges, sizes and
    /// style from the groups DXF keeps of R2007, the cell styles of its rows, columns and whole from the TABLECONTENT it
    /// keeps for a round trip or else from its own overrides (93 to 96), and its table style's cell styles from the
    /// style's rows, then those of its own (101 on) from the CELLSTYLEMAP AutoCAD writes in DXF alone; that map, and the
    /// extension dictionary of the table style that holds it, are not written from R2010, as AutoCAD writes no such object there (a file before it holds them).
    /// A REGION, 3DSOLID or BODY is written with its ACIS data in the data store of the file: where the section ACDSDATA
    /// holds its SAB, as a DXF of R2013 and later gives it, and where it holds SAT text, as a DXF of R2004 to R2010 gives
    /// it, turned into the SAB AutoCAD 2021 writes for R2018 and named by a GUID, the one its extended data kept (else one
    /// made of its handle, so that the same drawing gives the same bytes); the 11 solids and 3 regions of a drawing of
    /// AutoCAD 2004, 2007 and 2010 written so open in AutoCAD 2021 with <c>AUDIT</c> finding 0 errors and the volumes and
    /// areas of the DXF. The ACIS 4.00 text of R2000 and a SAT with a record the grammars do not place are left out. The
    /// section <c>THUMBNAILIMAGE</c> of the DXF (a bitmap of Windows without its file header, or a PNG file) is written as
    /// the preview of the DWG, the picture of the file in Explorer and in the Open dialog. A SHAPE is written where its DXF
    /// gives its number (group 70, or a number as its name), of the first text style of a file of shapes; one given by
    /// its name alone is left out. The FIELD and FIELDLIST of fields, the SORTENTSTABLE of the draw order of a block and
    /// the DATALINK of a table linked to data are written as AutoCAD writes them, with their class listed where the DXF
    /// lists none, as a drawing made in code does. A record of another type, and a record that has no handle, which a DWG cannot name, is
    /// left out, every handle to it written as 0 and every dictionary entry naming it dropped, and one Warn line of
    /// <see cref="GeometryHelperLog"/> counts them by type.
    /// </para>
    /// <para>
    /// The file is of AC1032 (AutoCAD 2018 and later), the form AutoCAD 2021 saves in, unless a version is given: AC1027
    /// (AutoCAD 2013), AC1024 (2010) or AC1018 (2004) are written too, a drawing of a later version made first into the
    /// DXF of the version, as <see cref="DxfDatabase.Save(string, string)"/> would give it, and what the version cannot
    /// hold left out or replaced as it is there (the objects of R2007 and later that a file of R2004 keeps as AutoCAD keeps
    /// them: the multileaders with the version they were made by, the texts of their graphics in 8 bits, the fields in
    /// the form of before R2007). AC1015 (2000) is written too (the file of sections in sequence AutoCAD 2000 has), and AC1021 (2007), a container of its own, a file header and pages coded by Reed-Solomon. The same bytes come of the same
    /// drawing every time.
    /// </para>
    /// <code>
    /// DxfDatabase database = DxfDatabase.Open("plan.dxf");
    /// DwgWriter.Write(database, "plan.dwg");
    /// </code>
    /// </remarks>
    public static class DwgWriter
    {
        /// <summary>The version written where none is given: AC1032, AutoCAD 2018 and later.</summary>
        public const string DefaultVersion = "AC1032";

        private static int _conversionCount;

        /// <summary>How many times <see cref="DwgWriter"/> invoked <see cref="DxfVersionConverter"/>; internal for tests.</summary>
        internal static int ConversionCount => Volatile.Read(ref _conversionCount);

        /// <summary>
        /// Writes a drawing database as a DWG file at a path, replacing whatever is there. A drawing that says AC1009 (R12) is
        /// converted first, as <see cref="DxfDatabase.ConvertR12(string, out IReadOnlyList{string})"/> converts it, and stays of
        /// R12 itself: its viewports keep their views. One that cannot be converted, such as one holding an MTEXT, is written as
        /// it is.
        /// </summary>
        /// <param name="database">The drawing.</param>
        /// <param name="path">The path of the file.</param>
        /// <param name="version">The version of the file: AC1032 (AutoCAD 2018), AC1027 (2013), AC1024 (2010), AC1021 (2007), AC1018 (2004) or AC1015 (2000).</param>
        /// <exception cref="ArgumentNullException">Thrown when the drawing or the path is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the version is not written; the message names it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be written.</exception>
        public static void Write(DxfDatabase database, string path, string version = DefaultVersion)
        {
            Need(database, nameof(database));
            Need(path, nameof(path));
            byte[] bytes = ToDwg(database, version);
            DxfDatabase.WriteWhole(path, stream => stream.Write(bytes, 0, bytes.Length));
        }

        /// <summary>
        /// Writes a drawing database as a DWG file to a stream, where it stands. A drawing of R12 is converted first, as at a
        /// path.
        /// </summary>
        /// <param name="database">The drawing.</param>
        /// <param name="stream">The stream; it is written to and left open.</param>
        /// <param name="version">The version of the file: AC1032 (AutoCAD 2018), AC1027 (2013), AC1024 (2010), AC1021 (2007), AC1018 (2004) or AC1015 (2000).</param>
        /// <exception cref="ArgumentNullException">Thrown when the drawing or the stream is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the version is not written; the message names it.</exception>
        public static void Write(DxfDatabase database, Stream stream, string version = DefaultVersion)
        {
            Need(database, nameof(database));
            Need(stream, nameof(stream));
            byte[] bytes = ToDwg(database, version);
            stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// Writes the shapes of a document as a DWG file at a path, replacing whatever is there: the drawing
        /// <see cref="DxfWriter"/> makes of them, each on its layer.
        /// </summary>
        /// <param name="document">The document.</param>
        /// <param name="path">The path of the file.</param>
        /// <param name="version">The version of the file: AC1032 (AutoCAD 2018), AC1027 (2013), AC1024 (2010), AC1021 (2007), AC1018 (2004) or AC1015 (2000).</param>
        /// <exception cref="ArgumentNullException">Thrown when the document or the path is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the version is not written; the message names it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be written.</exception>
        public static void Write(DxfDocument document, string path, string version = DefaultVersion)
        {
            Need(document, nameof(document));
            Need(path, nameof(path));
            byte[] bytes = ToDwg(TextOf(document, version), version);
            DxfDatabase.WriteWhole(path, stream => stream.Write(bytes, 0, bytes.Length));
        }

        /// <summary>
        /// Writes the shapes of a document as a DWG file to a stream, where it stands.
        /// </summary>
        /// <param name="document">The document.</param>
        /// <param name="stream">The stream; it is written to and left open.</param>
        /// <param name="version">The version of the file: AC1032 (AutoCAD 2018), AC1027 (2013), AC1024 (2010), AC1021 (2007), AC1018 (2004) or AC1015 (2000).</param>
        /// <exception cref="ArgumentNullException">Thrown when the document or the stream is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the version is not written; the message names it.</exception>
        public static void Write(DxfDocument document, Stream stream, string version = DefaultVersion)
        {
            Need(document, nameof(document));
            Need(stream, nameof(stream));
            byte[] bytes = ToDwg(TextOf(document, version), version);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static string TextOf(DxfDocument document, string version)
        {
            Check(version);

            // Always the text of AC1032: a version before it is made of that text by DxfVersionConverter, as ToDwg does for any text.
            var writer = new DxfWriter { Version = DefaultVersion, CodePage = "ANSI_1252" };

            foreach (DxfShape shape in document.Shapes)
            {
                writer.Add(shape);
            }

            return writer.ToString();
        }

        private static void Need(object value, string name)
        {
            if (value == null)
            {
                throw new ArgumentNullException(name);
            }
        }

        private static string Check(string version)
        {
            Need(version, nameof(version));
            string named = version.Trim().ToUpperInvariant();

            if (Array.IndexOf(DwgFileWriter.Versions, named) < 0)
            {
                throw new NotSupportedException(
                    "A DWG file of "
                        + named
                        + " ("
                        + DwgContainer.ReleaseOf(named)
                        + ") is not written; AC1032 (AutoCAD 2018), AC1027 (2013), AC1024 (2010), AC1021 (2007), AC1018 (2004) and AC1015 (2000) are."
                );
            }

            return named;
        }

        /// <summary>
        /// The text of a drawing in the form of <paramref name="named"/>: as it is for AC1032, which is how a drawing made
        /// in code and every drawing read from a DWG is written, and for a text of the version already; else as
        /// <see cref="DxfVersionConverter"/> gives it, as a DXF saved in that version, what the version cannot hold left out
        /// or replaced and told in one Info line. A text of R12 to R14, which the converter does not take, is written as it is.
        /// (An R2007 or R2010 drawing that holds a listed visual style is converted by the callers, not here.)
        /// </summary>
        private static string InVersion(string text, string named, IDictionary<string, int> left)
        {
            int target = DxfVersions.Number(named);
            int source = DwgDrawing.SourceOf(text);

            if (!NeedsConversion(source, target))
            {
                return text;
            }

            Interlocked.Increment(ref _conversionCount);
            var told = new List<string>();
            string converted = DxfVersionConverter.Convert(text, target, told, null, true, left);
            LogConversion(named, told);
            return converted;
        }

        private static bool NeedsConversion(int source, int target) =>
            target != DxfVersions.Number(DefaultVersion) && source != target && source >= DxfVersions.Number("AC1015");

        private static void LogConversion(string named, IReadOnlyCollection<string> told)
        {
            if (told.Count > 0)
            {
                GeometryHelperLog.Info("DwgWriter: for " + named + ": " + string.Join(" ", told));
            }
        }

        /// <summary>
        /// The bytes of the DWG file of <paramref name="database"/> in <paramref name="version"/>, streamed from the
        /// database's records without building a whole-drawing DXF string.
        /// </summary>
        internal static byte[] ToDwg(DxfDatabase database, string version) => ToDwg(database, version, out _);

        /// <summary>
        /// The bytes of the DWG file of <paramref name="database"/> in <paramref name="version"/>, with the types of record
        /// left out, each with how many, in ordinal order of the type.
        /// </summary>
        internal static byte[] ToDwg(DxfDatabase database, string version, out IDictionary<string, int> leftOut) =>
            ToDwg(database, version, out leftOut, null);

        /// <summary>
        /// The bytes of the DWG file of <paramref name="database"/>, as
        /// <see cref="ToDwg(DxfDatabase, string, out IDictionary{string, int})"/>, telling progress as a share from 0 to 1.
        /// </summary>
        internal static byte[] ToDwg(
            DxfDatabase database,
            string version,
            out IDictionary<string, int> leftOut,
            IProgress<double> progress
        ) => ToDwg(database, version, out leftOut, progress, null);

        /// <summary>
        /// The bytes of the DWG file of <paramref name="database"/>, as
        /// <see cref="ToDwg(DxfDatabase, string, out IDictionary{string, int}, IProgress{double})"/>, written as a drawing
        /// template whose description is <paramref name="templateDescription"/> (null or empty for none), without building a
        /// whole-drawing DXF string.
        /// </summary>
        internal static byte[] ToDwg(
            DxfDatabase database,
            string version,
            out IDictionary<string, int> leftOut,
            IProgress<double> progress,
            string templateDescription
        )
        {
            Need(database, nameof(database));
            string named = Check(version);
            ProgressSteps steps = ProgressSteps.Of(progress);
            DxfFile written = WithTextsPlaced(database, Upgraded(database, named).ForDwg()).File;
            DwgDrawing drawing;

            using (written.LeavingOutUnused())
            {
                drawing = DrawingOf(written, named, steps);
            }

            // What AutoCAD 2021 reads where a header says nothing, which the writer's values for a new drawing would not be.
            drawing.SayWhereSilent("MEASUREMENT", 70, (int)database.Measurement);
            drawing.SayWhereSilent("HIDETEXT", 280, database.HideText);
            drawing.SayWhereSilent("DIMASSOC", 280, database.DimAssoc);
            return WriteDrawing(drawing, named, steps, templateDescription, out leftOut);
        }

        // A DWG is of R2000 or later, and a viewport of R12 keeps its view in its extended data: a drawing that says AC1009 is
        // converted first, into another one, so that the caller's is not changed. One that says no version is not converted:
        // it is as often a few lines written by hand, with records of any version. One that ConvertR12 refuses (an MTEXT in a
        // file of R12, or handles that leave no room) is written as it is, and refused only where the writer itself cannot
        // write it.
        private static DxfDatabase Upgraded(DxfDatabase database, string named)
        {
            if (database.Version == null || !database.IsR12 || database.File.IsDetached)
            {
                return database;
            }

            try
            {
                DxfDatabase converted = database.ConvertR12(named, out IReadOnlyList<string> told);
                LogConversion(named, told);
                converted.File.CurrentTrueColor = database.File.CurrentTrueColor;
                converted.File.DwgIsolines = database.File.DwgIsolines;
                PlaceTexts(converted, database.FontSearchPath);
                return converted;
            }
            catch (Exception refused) when (refused is NotSupportedException || refused is OverflowException)
            {
                GeometryHelperLog.Info("DwgWriter: the drawing of R12 is written as it is: " + refused.Message);
                return database;
            }
        }

        // A DXF of R2000 and later with a text AutoCAD would work out on opening it, justified at one point for both or aligned
        // or fitted at another angle than its points' (not one read from a DWG, which AutoCAD takes as it stands): the texts
        // are placed in a copy, so that the caller's drawing is not changed.
        private static DxfDatabase WithTextsPlaced(DxfDatabase database, DxfDatabase whole)
        {
            DxfFile file = whole.File;

            if (database.File.FromDwg || file.IsDetached || !file.Supports(1015) || !file.HoldsTextsToWorkOut())
            {
                return whole;
            }

            DxfDatabase copy = whole.CopyToWrite();
            PlaceTexts(copy, database.FontSearchPath);
            return copy;
        }

        // What AutoCAD 2021 works out on opening a DXF and takes as it stands from a DWG: a DXF of R12 may give a justified
        // text its second point for its first too, which is placed about its second point where the fonts measure it, and an
        // aligned or fitted text takes the angle of its points.
        private static void PlaceTexts(DxfDatabase database, string fonts)
        {
            database.FontSearchPath = fonts;

            foreach (DxfBlockTableRecord block in database.BlockTable)
            {
                foreach (DxfEntity entity in block)
                {
                    if (entity is DxfDBText text)
                    {
                        text.RealignAsADxfOpens();
                    }
                    else if (entity is DxfBlockReference insert)
                    {
                        foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                        {
                            attribute.RealignAsADxfOpens();
                        }
                    }
                }
            }
        }

        private static bool HasListedVisualStyle(DwgDrawing drawing) =>
            drawing.Objects.Exists(r => r.Type == "VISUALSTYLE" && DwgObjectWriter.IsListedVisualStyle(r));

        private static bool HasEmbeddedAttribute(DwgDrawing drawing) =>
            DxfVersionConverter.HasEmbeddedMTextAttribute(
                drawing.All,
                r => r.Type,
                (r, code) => r.Body.Exists(g => g.Key == code)
            );

        private static bool HasAcadMlatt(DwgDrawing drawing) =>
            drawing.Objects.Exists(r =>
                r.Type == "DICTIONARY"
                && r.Body.Exists(g => g.Key == 3 && g.Value.Trim() == DxfVersionConverter.MTextAttributeEntry)
            );

        // R2000 keeps the background of an MTEXT in the extended data of ACAD, and every version before R2018 its frame and columns:
        // R2018 keeps them in the MTEXT's own groups.
        private static bool HasMTextData(DwgDrawing drawing, string block) =>
            drawing.All.Any(r => r.Type == "MTEXT" && r.XData.Exists(g => g.Key == 1000 && g.Value.Trim() == block));

        // R2000 and R2004 keep the unit of a block in the extended data of ACAD, and whether it may be exploded and its scaling in
        // its extension dictionary: from R2007 they are the record's own.
        private static bool HasBlockRecordData(DwgDrawing drawing) =>
            drawing.All.Any(r =>
                r.Type == "BLOCK_RECORD" && r.XData.Exists(g => g.Key == 1000 && g.Value.Trim() == "DesignCenter Data")
            )
            || drawing.Objects.Exists(r =>
                r.Type == "DICTIONARY" && r.Body.Exists(g => g.Key == 3 && g.Value.Trim() == "AcDbBlockTableRecordData")
            );

        // R2000 and R2004 keep the lock of an attribute's position in the extended data of AcDbAttr, R2007 and later in its own 280.
        private static bool HasAttributeLock(DwgDrawing drawing) =>
            drawing.All.Any(r =>
                DxfVersionConverter.IsMTextAttributeEntity(r.Type)
                && r.XData.Exists(g => g.Key == 1001 && g.Value.Trim() == DxfVersionConverter.AttributeXDataApp)
            );

        private static bool NeedsPostParseConversion(DwgDrawing drawing, int source, int target) =>
            source >= DxfVersions.Number("AC1015")
            && (
                (target < 1027 && HasListedVisualStyle(drawing))
                || (target < 1032 && HasEmbeddedAttribute(drawing))
                || (target >= 1032 && source < 1032 && HasAcadMlatt(drawing))
                || (target >= 1032 && source < 1021 && (HasBlockRecordData(drawing) || HasAttributeLock(drawing)))
                || (target >= 1032 && source < 1018 && HasMTextData(drawing, "ACAD_MTEXT_BBRT"))
                || (target >= 1032 && source < 1032 && HasMTextData(drawing, "ACAD_MTEXT_TEXT_BORDERS_BEGIN"))
                || (target >= 1032 && source < 1032 && HasMTextData(drawing, "ACAD_MTEXT_COLUMN_INFO_BEGIN"))
            );

        private static readonly IReadOnlyDictionary<string, int> NothingBroken = new Dictionary<string, int>();

        // The width and the height the fonts give the words of the MTEXT of a handle, or of the attribute of several lines of
        // it: those its record gives, which are none, where they are not measured.
        private static (double Width, double Height) Measure(DxfDatabase database, ulong handle)
        {
            DxfMText text = DwgMTextSize.MTextOf(database, handle);
            return text == null ? (0.0, 0.0) : (text.ActualWidth, text.ActualHeight);
        }

        private static DwgDrawing DrawingOf(DxfFile file, string named, ProgressSteps steps)
        {
            // A dynamic block of a drawing before R2010 is anonymous in it, as AutoCAD saves one.
            int target = DxfVersions.Number(named);
            DxfFile held = file.Database?.WithColumnsInRecords(file, target) ?? file;
            held = held.Database?.WithRoundTripData(held, target, true) ?? held;
            held = held.Database?.WithTableStyles(held) ?? held;
            // Asked of the drawing itself, whose tables are read already, and done in a copy of the file as it stands now.
            held = file.Database?.WithTableLines(held) ?? held;
            held = file.Database?.WithTableBreaks(held) ?? held;
            DwgDrawing drawing = RecordsOf(held.Database?.WithAnonymousNames(held, target) ?? held, named, steps);
            drawing.MergeKeptNetworks(file.RawObjects, DxfVersions.Number(named));
            drawing.AddRawObjects(file.RawObjects);
            drawing.MTextSizes = file.MTextSizes;
            drawing.MeasureMText = handle => Measure(file.Database, handle);

            if (file.MTextSizes != null && file.Database != null)
            {
                drawing.TextStyleLooks = DwgMTextSize.Looks(file.Database);
                drawing.ColumnsOfMText = handle => DwgMTextSize.ColumnsOf(DwgMTextSize.MTextOf(file.Database, handle));
            }

            drawing.DropUnusedAnonymousBlocks(NamedBlocks(file));

            // AutoCAD 2021's own DWG of R2010 and later keeps no table style's left-out title or header: the save says so.
            int suppressing =
                target < 1024
                    ? 0
                    : file.Database?.TableStyleDictionary?.Count(entry =>
                        entry.Value is DxfTableStyle style && (style.IsTitleSuppressed || style.IsHeaderSuppressed)
                    ) ?? 0;

            // Nor, before R2010, a multileader style's vertical text attachment: its own of R2007 is read back horizontal.
            int vertical =
                target >= 1024
                    ? 0
                    : file.Database?.MLeaderStyleDictionary?.Count(entry =>
                        entry.Value is DxfMLeaderStyle style
                        && style.TextAttachmentDirection == DxfTextAttachmentDirection.AttachmentVertical
                    ) ?? 0;

            // Nor, before R2010, a table's header shown over a style that leaves it out: the title is kept, the header is not.
            int headers = target >= 1024 ? 0 : HeadersShownOverStyle(file.Database);

            // From R2004 a page setup or a layout names the view to plot by its record: a name of no view goes.
            int unnamed = target < 1018 ? 0 : ViewsNotHeld(file.Database);

            // What was broken in the DWG the drawing was read from is not in it, and so is left out of this one; so are the
            // groups of 2D constraints an erasure took out of it.
            if (
                file.BrokenObjects?.Count > 0
                || file.ConstraintGroupsDropped > 0
                || suppressing > 0
                || vertical > 0
                || headers > 0
                || unnamed > 0
            )
            {
                var left =
                    drawing.LeftByVersion == null
                        ? new Dictionary<string, int>(StringComparer.Ordinal)
                        : new Dictionary<string, int>(drawing.LeftByVersion, StringComparer.Ordinal);

                void Leave(string name, int number) =>
                    left[name] = left.TryGetValue(name, out int count) ? count + number : number;

                foreach (KeyValuePair<string, int> pair in file.BrokenObjects ?? NothingBroken)
                {
                    Leave(pair.Key, pair.Value);
                }

                if (file.ConstraintGroupsDropped > 0)
                {
                    Leave("ACDBASSOC2DCONSTRAINTGROUP", file.ConstraintGroupsDropped);
                }

                if (suppressing > 0)
                {
                    Leave("TABLESTYLE title or header suppression", suppressing);
                }

                if (vertical > 0)
                {
                    Leave("MLEADERSTYLE vertical text attachment", vertical);
                }

                if (headers > 0)
                {
                    Leave("TABLE header shown over its style", headers);
                }

                if (unnamed > 0)
                {
                    Leave("page setup's or layout's name of a view to plot", unnamed);
                }

                drawing.LeftByVersion = left;
            }
            drawing.ChangedTables = file.ChangedTables.Select(item => item.Handle);
            drawing.MakeChangedContents();
            return drawing;
        }

        // How many tables show their header over a table style that leaves it out. The tables are looked through only where
        // a style does.
        private static int HeadersShownOverStyle(DxfDatabase database)
        {
            if (
                database?.TableStyleDictionary?.Any(entry =>
                    entry.Value is DxfTableStyle style && style.IsHeaderSuppressed
                ) != true
            )
            {
                return 0;
            }

            return database
                .BlockTable.SelectMany(block => block.OfType<DxfTable>())
                .Count(table =>
                    !table.IsHeaderSuppressed && table.TableStyle is DxfTableStyle style && style.IsHeaderSuppressed
                );
        }

        // How many page setups and layouts name a view to plot that the drawing has not.
        private static int ViewsNotHeld(DxfDatabase database)
        {
            if (database == null)
            {
                return 0;
            }

            return new[] { database.PlotSettingsDictionary, database.LayoutDictionary }
                .Where(dictionary => dictionary != null)
                .SelectMany(dictionary => dictionary)
                .Count(entry =>
                    entry.Value is DxfPlotSettings setup
                    && setup.PlotViewName.Trim().Length > 0
                    && !database.ViewTable.Has(setup.PlotViewName.Trim())
                );
        }

        // The handles of the block records of the drawing itself whose names are not anonymous ones.
        private static HashSet<ulong> NamedBlocks(DxfFile file)
        {
            var handles = new HashSet<ulong>();

            foreach (DxfBlockTableRecord block in file.Database?.BlockTable ?? Enumerable.Empty<DxfBlockTableRecord>())
            {
                if (
                    !block.Name.StartsWith("*", StringComparison.Ordinal)
                    && ulong.TryParse(
                        block.Handle,
                        NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture,
                        out ulong handle
                    )
                )
                {
                    handles.Add(handle);
                }
            }

            return handles;
        }

        private static DwgDrawing RecordsOf(DxfFile file, string named, ProgressSteps steps)
        {
            int source = DxfVersions.Number(file.CurrentVersion());
            int target = DxfVersions.Number(named);

            if (!NeedsConversion(source, target))
            {
                DwgDrawing parsed = DwgDrawing.Parse(file, steps);

                if (!NeedsPostParseConversion(parsed, source, target))
                {
                    parsed.CurrentTrueColor = file.CurrentTrueColor;
                    parsed.Isolines = file.DwgIsolines;
                    return parsed;
                }
            }

            Interlocked.Increment(ref _conversionCount);
            var told = new List<string>();
            DwgDrawing drawing = DwgDrawing.ParseConverted(file, target, told, steps);
            drawing.CurrentTrueColor = file.CurrentTrueColor;
            drawing.Isolines = file.DwgIsolines;
            LogConversion(named, told);
            return drawing;
        }

        /// <summary>The bytes of the DWG file of the DXF <paramref name="text"/> in <paramref name="version"/>.</summary>
        internal static byte[] ToDwg(string text, string version) => ToDwg(text, version, out _);

        /// <summary>
        /// The bytes of the DWG file of the DXF <paramref name="text"/> in <paramref name="version"/>, with the types of record
        /// left out, each with how many, in ordinal order of the type.
        /// </summary>
        internal static byte[] ToDwg(string text, string version, out IDictionary<string, int> leftOut) =>
            ToDwg(text, version, out leftOut, null);

        /// <summary>
        /// The bytes of the DWG file of the DXF <paramref name="text"/>, as <see cref="ToDwg(string, string, out IDictionary{string, int})"/>,
        /// how far it has got told to <paramref name="progress"/> as a share from 0 to 1, in thousandths, never going back:
        /// the text taken apart to 0.55, the objects written to 0.95, the file put together to 1.
        /// </summary>
        internal static byte[] ToDwg(
            string text,
            string version,
            out IDictionary<string, int> leftOut,
            IProgress<double> progress
        ) => ToDwg(text, version, out leftOut, progress, null);

        /// <summary>
        /// The bytes of the DWG file of the DXF <paramref name="text"/>, as
        /// <see cref="ToDwg(string, string, out IDictionary{string, int}, IProgress{double})"/>, written as a drawing template
        /// whose description is <paramref name="templateDescription"/> (null or empty for none), as AutoCAD's Template Options
        /// writes one into the file's AcDb:Template section.
        /// </summary>
        internal static byte[] ToDwg(
            string text,
            string version,
            out IDictionary<string, int> leftOut,
            IProgress<double> progress,
            string templateDescription
        )
        {
            string named = Check(version);
            ProgressSteps steps = ProgressSteps.Of(progress);
            int source = DwgDrawing.SourceOf(text);
            int target = DxfVersions.Number(named);
            var left = new Dictionary<string, int>(StringComparer.Ordinal);
            DwgDrawing drawing = DwgDrawing.Parse(InVersion(text, named, left), steps, source > 0 && source < 1021);

            if (!NeedsConversion(source, target) && NeedsPostParseConversion(drawing, source, target))
            {
                Interlocked.Increment(ref _conversionCount);
                var told = new List<string>();
                string converted = DxfVersionConverter.Convert(text, target, told, null, true, left);
                LogConversion(named, told);
                drawing = DwgDrawing.Parse(converted, steps, source < 1021);
            }

            drawing.LeftByVersion = left;

            return WriteDrawing(drawing, named, steps, templateDescription, out leftOut);
        }

        private static byte[] WriteDrawing(
            DwgDrawing drawing,
            string named,
            ProgressSteps steps,
            string templateDescription,
            out IDictionary<string, int> leftOut
        )
        {
            drawing.TemplateDescription = templateDescription;
            drawing.SatBodiesToSab(AcisFormat.For(named));
            byte[] bytes = DwgFileWriter.Write(drawing, named, out DwgFileWriter writer, steps);
            steps?.Done();
            leftOut = writer.LeftOut;
            int left = 0;

            // What the version cannot hold never reached the writer: it is left out of the DWG all the same.
            if (drawing.LeftByVersion != null)
            {
                foreach (KeyValuePair<string, int> pair in drawing.LeftByVersion)
                {
                    leftOut[pair.Key] = leftOut.TryGetValue(pair.Key, out int count) ? count + pair.Value : pair.Value;
                }
            }

            if (writer.LeftOut.Count > 0)
            {
                var line = new StringBuilder("DwgWriter: left out, not written yet or not held by the version:");

                foreach (KeyValuePair<string, int> pair in writer.LeftOut)
                {
                    line.Append(' ')
                        .Append(pair.Key)
                        .Append(' ')
                        .Append(pair.Value.ToString(CultureInfo.InvariantCulture));
                    left += pair.Value;
                }

                GeometryHelperLog.Warn(line.ToString());
            }

            GeometryHelperLog.Info(
                "DwgWriter: wrote a DWG of "
                    + DwgContainer.ReleaseOf(named)
                    + " with "
                    + writer.Written.ToString(CultureInfo.InvariantCulture)
                    + " objects, "
                    + left.ToString(CultureInfo.InvariantCulture)
                    + " left out, "
                    + bytes.Length.ToString(CultureInfo.InvariantCulture)
                    + " bytes."
            );
            return bytes;
        }
    }
}
