using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A DXF file opened to be edited and saved again, as AutoCAD's <c>Database</c> is a drawing: its model space, paper space
    /// and blocks, its layers and linetypes, and its header; every byte of what is not changed kept as it was read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Opened and saved with nothing changed, a file is written back byte for byte, whatever its version (R12 to R2018), line
    /// ends, padding, code page or the sections and entities the library does not read. A change writes the records it is
    /// about anew in the file's own style, and every other record keeps its bytes.
    /// </para>
    /// <para>
    /// The objects are used directly, as AutoCAD's are inside a transaction; there is no <c>ObjectId</c> and no transaction:
    /// </para>
    /// <code>
    /// // AutoCAD: btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
    /// //          btr.AppendEntity(line); tr.AddNewlyCreatedDBObject(line, true);
    /// DxfDatabase db = DxfDatabase.Open("plan.dxf");
    /// db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)) { Layer = "steel", ColorIndex = 1 });
    /// foreach (DxfEntity entity in db.ModelSpace) { ... }   // DxfLine, ..., DxfUnknownEntity
    /// db.Save("copy.dxf");
    /// </code>
    /// <para>
    /// A file is read as <see cref="DxfReader"/> reads it, a binary DXF and one cut short refused with its messages; its
    /// coordinates are the file's own, no unit scaled. Editing is for one thread at a time.
    /// </para>
    /// </remarks>
    public sealed partial class DxfDatabase
    {
        // The versions a new drawing is made of: those of R2000 on, whose records are those the writer writes.
        private static readonly string[] NewVersions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        private readonly DxfBlockTableRecord _model;
        private readonly DxfBlockTableRecord _paper;
        private readonly DxfBlockTable _blockTable;
        private DxfLayerTable _layerTable;
        private DxfLinetypeTable _linetypeTable;
        private DxfTextStyleTable _textStyleTable;
        private DxfDimStyleTable _dimStyleTable;

        // asWritten: the records as they stand, for a copy made to be saved. ofDxf: a DXF, whose splines in the periodic form
        // are clamped. asFile: and that one given from outside, read in all as AutoCAD reads a DXF; not the library's own
        // bytes or text read back (OpenState, ParseState), whose records are those a drawing held.
        private DxfDatabase(
            DxfFile file,
            bool asWritten = false,
            bool ofDwg = false,
            CancellationToken stop = default,
            bool ofDxf = false,
            bool asFile = false
        )
        {
            File = file;
            file.Database = this;

            // A state's note of what was written into its drawing (SaveState).
            if (!asFile)
            {
                file.TakeWritten();
            }

            // Before anything is read of its entities, which would keep the records as they stood.
            if (!asWritten)
            {
                NameTextsOfTheFirstStyle(ofDxf);
            }

            // Model space and paper space stand for their records from the first: their handles, owners and extended data are
            // there whether or not the block table is read, and their entities are read when first asked for.
            _model = new DxfBlockTableRecord(file, DxfSpaceKind.Model);
            _paper = new DxfBlockTableRecord(file, DxfSpaceKind.Paper);
            _blockTable = new DxfBlockTable(this, file.TableItem("BLOCK_RECORD"));
            _blockTable.Load(stop);

            if (!asWritten)
            {
                DxfPdfDefinition.MigrateLegacyDictionary(this);
                ReassembleMTextAttributes();
                TakeTrueNames();
                Recompose(ofDwg, stop);
                JoinBrokenTables();

                if (ofDxf || ofDwg)
                {
                    ReadSplinesAsAutoCad(asFile);
                }
            }
        }

        // A text of a DXF that names no style is of the first of the STYLE table, as AutoCAD reads it. Where that is Standard,
        // as in nearly every drawing, it is left as it is; else the style is written into each such text in the memory, so that
        // it is read, measured and copied as of that style, and a text made later that names none is still of Standard. A save
        // writes the records not edited since as they were read (DxfFile.AsRead).
        private void NameTextsOfTheFirstStyle(bool ofDxf)
        {
            // In a file of R12 such a text is of Standard wherever that stands in the table, as AutoCAD 2021 reads one.
            if (!ofDxf || IsR12)
            {
                return;
            }

            string first = File.FirstTextStyle();

            if (!string.Equals(first, "Standard", StringComparison.OrdinalIgnoreCase))
            {
                File.NameFirstStyle(first);
            }
        }

        /// <summary>A file opened to be saved, read as it stands: nothing of an older form is taken over into it.</summary>
        internal static DxfDatabase AsWritten(DxfFile file) => new DxfDatabase(file, true);

        /// <summary>
        /// Makes a new drawing with nothing in it, of a version, as AutoCAD's <c>new Database(true, true)</c> makes one of its
        /// own: the drawing <see cref="DxfWriter"/> writes with no shape, in millimetres, with model space and paper space, two
        /// layouts, the layer 0, the text style Standard, the dimension styles Standard and ISO-25 and the named object
        /// dictionary, its header naming the version given (<c>$ACADVER</c>) and its records giving what that version added to
        /// them, as AutoCAD writes them: from R2004 on how many objects of each class there are, without which AutoCAD opens no
        /// drawing of those versions, and the layouts' shade plot; from R2007 on the unit, explodability and scaling of model
        /// space and paper space. <c>new DxfDatabase("AC1024")</c> is a drawing of R2010, the oldest a
        /// dynamic block is made in (<see cref="DxfBlockTableRecord.AddLinearParameter"/>); <c>"AC1015"</c> gives the very
        /// text <c>new DxfWriter().ToString()</c> gives, but for ISO-25 and what says it is metric (both below) and the code
        /// page its header names after the version (<c>$DWGCODEPAGE</c> ANSI_1252), as AutoCAD's own empty drawings of every version from R2000 name it: so that a
        /// reader that goes by it, as ezdxf does, takes the text of a drawing of R2007 or later, Korean text copied into it among
        /// it, for the UTF-8 it is written in, which it took for ANSI_1252 without it.
        /// <para>
        /// ISO-25 is current, as in AutoCAD 2021's metric template acadiso.dwt saved as each of these versions: <c>$DIMSTYLE</c>
        /// names it and the header and the style hold the same values, arrowheads and text 2.5, a gap of 0.625, two decimal
        /// places and a decimal comma, each of the 20 that differ from AutoCAD's own written into both, as AutoCAD writes them;
        /// Standard holds AutoCAD's own (arrowheads 0.18), as acadiso.dwt's does. So <see cref="GetDimstyleData"/> gives
        /// ISO-25 in every variable, and AutoCAD, which reads a variable the header leaves out as its imperial drawing has it,
        /// reads the same.
        /// </para>
        /// <para>
        /// The drawing says what else acadiso.dwt has and a header left out does not: <c>$MEASUREMENT</c> 1, <c>$HIDETEXT</c> 1,
        /// <c>$DIMASSOC</c> 2, <c>$PSOLWIDTH</c> 5 and <c>$PSOLHEIGHT</c> 80, those AutoCAD keeps out of the header before
        /// R2004 or R2007 each in a DICTIONARYVAR, so that AutoCAD 2021 opens a new drawing of any of the six versions as one of
        /// millimetres.
        /// </para>
        /// </summary>
        /// <param name="version">The version, as <see cref="Version"/> names it: AC1015 (R2000), AC1018 (R2004), AC1021
        /// (R2007), AC1024 (R2010), AC1027 (R2013) or AC1032 (R2018), letters of either case.</param>
        /// <exception cref="ArgumentNullException">Thrown when the version is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the version is none of those six: a drawing of R12 to R14 is not
        /// made this way, its records not those of the writer's drawing.</exception>
        public DxfDatabase(string version)
            : this(DxfFile.Parse(Empty(version)))
        {
            _newDrawing = true;
            SayNewDrawing();
        }

        // Whether the drawing was made new in code, not read: its saves are given what only code leaves out.
        private readonly bool _newDrawing;

        // What the writer's drawing does not say and a drawing of AutoCAD's acadiso.dwt has: written, so that the drawing saved
        // and read again is the one made. AutoCAD 2021 opens a file that gives none of them as one of inches. Before R2004
        // AutoCAD keeps DIMASSOC and HIDETEXT out of the header, and before R2007 the polysolid's size, each a DICTIONARYVAR.
        private void SayNewDrawing()
        {
            Set("$MEASUREMENT", 70, "1");

            if (File.Supports(1018))
            {
                Set("$HIDETEXT", 280, "1");
                Set("$DIMASSOC", 280, "2");
            }
            else
            {
                SetVariable("DIMASSOC", "2");
                SetVariable("HIDETEXT", "1");
            }

            if (File.Supports(1021))
            {
                Set("$PSOLWIDTH", 40, "5.0");
                Set("$PSOLHEIGHT", 40, "80.0");
            }
            else
            {
                SetVariable("PSOLHEIGHT", "80.000000");
                SetVariable("PSOLWIDTH", "5.000000");

                // The class counts the first variable added alone; R2004 counts each, and nothing is counted before it.
                File.CountClassBy("DICTIONARYVAR", 1);
            }
        }

        /// <summary>The file the drawing is kept in.</summary>
        internal DxfFile File { get; }

        /// <summary>The highest number of an entry <c>*A</c> given a scale added while the drawing is open (check D35e).</summary>
        internal long ScaleEntriesGiven { get; set; }

        /// <summary>The text of the writer's drawing with no shape, its header naming a version from R2000 on.</summary>
        private static string Empty(string version)
        {
            if (version == null)
            {
                throw new ArgumentNullException(nameof(version));
            }

            string named = version.Trim().ToUpperInvariant();

            if (Array.IndexOf(NewVersions, named) < 0)
            {
                throw new ArgumentException(
                    "A new drawing is of AC1015 (R2000), AC1018, AC1021, AC1024, AC1027 or AC1032 (R2018); "
                        + version
                        + " is none of them.",
                    nameof(version)
                );
            }

            return new DxfWriter
            {
                Version = named,
                CodePage = "ANSI_1252",
                Iso25Current = true,
            }.ToString();
        }

        #region Opening and saving

        /// <summary>
        /// Opens a DXF file from a path.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <returns>The drawing, every byte of the file kept.</returns>
        /// <remarks>
        /// A SPLINE is read as AutoCAD 2021 reads it from a DXF: one in the periodic form is clamped at its seam, so that the
        /// cubic of the points (0, 0), (30, 0), (30, 15) and (20, 15) with the knots 0, 30, 45, 55 and 80 takes 7 control points
        /// and 11 knots, and a clamped record of the flag 2048 is not periodic.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DXF, is binary, or is cut short, the message naming
        /// the line; or when its header names a code page that does not read each byte of ASCII as itself; as
        /// <see cref="DxfReader"/> refuses it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        public static DxfDatabase Open(string path) => Open(path, CancellationToken.None);

        /// <summary>
        /// Opens a DXF file from a path as <see cref="Open(string)"/> does, giving it up when a token says so: the walk over
        /// the records of the file looks at it every 4 096 records, 0.6 ms of the walk at a million entities, so that a file
        /// of 77 MB, whose walk takes 170 ms, is given up within a few milliseconds of the token being stopped. For the
        /// presenter, which opens a drawing on a worker thread that Esc stops.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="stop">What stops the opening.</param>
        /// <returns>The drawing, as <see cref="Open(string)"/> gives it.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the walk is done.</exception>
        internal static DxfDatabase Open(string path, CancellationToken stop)
        {
            var database = new DxfDatabase(DxfFile.Open(path, stop), stop: stop, ofDxf: true, asFile: true);
            database._filename = database._originalFileName = Path.GetFullPath(path);
            return database;
        }

        /// <summary>
        /// Opens a DXF file from a stream, from where the stream stands to its end.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <returns>The drawing, every byte of it kept.</returns>
        /// <remarks>Its records are read as <see cref="Open(string)"/> reads those of a file.</remarks>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DXF, is binary, or is cut short, as <see cref="Open(string)"/> refuses it.</exception>
        public static DxfDatabase Open(Stream stream) =>
            new DxfDatabase(DxfFile.Open(stream), ofDxf: true, asFile: true);

        /// <summary>
        /// Opens a DXF file from bytes the drawing then holds as its own, not copied, read as <see cref="Open(Stream)"/> reads a
        /// stream of them: for bytes made for the drawing alone, as the presenter unpacks a drawing kept for undo, so that a
        /// drawing of 73 MB is not held twice while it is read. The bytes are not to be changed after.
        /// </summary>
        internal static DxfDatabase Open(byte[] bytes, int length) => Open(bytes, length, CancellationToken.None);

        /// <summary>
        /// Opens a DXF file from bytes as <see cref="Open(byte[], int)"/> does, giving it up when a token says so, as
        /// <see cref="Open(string, CancellationToken)"/> does: for a drawing read ahead on a worker thread, which an edit lets go
        /// of while its record walk, 170 ms at a million entities, is on, so that the next reading is not kept waiting.
        /// </summary>
        /// <param name="bytes">The bytes, not to be changed after.</param>
        /// <param name="length">How many of them the drawing has.</param>
        /// <param name="stop">What stops the opening.</param>
        /// <returns>The drawing, as <see cref="Open(byte[], int)"/> gives it.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the walk is done.</exception>
        internal static DxfDatabase Open(byte[] bytes, int length, CancellationToken stop) =>
            new DxfDatabase(DxfFile.Open(bytes, length, stop), stop: stop, ofDxf: true, asFile: true);

        // What the library wrote of a drawing itself, read back: a step of an undo list (SaveState) or a copy (ToText). Its
        // records are taken as the drawing held them, where those of a file given from outside are read as AutoCAD reads a
        // DXF: a periodic spline of fit points, held clamped with the flag 2048, would lose the flag. A spline written in
        // the periodic form is clamped either way.
        internal static DxfDatabase OpenState(Stream stream) => new DxfDatabase(DxfFile.Open(stream), ofDxf: true);

        internal static DxfDatabase OpenState(byte[] bytes, int length, CancellationToken stop = default) =>
            new DxfDatabase(DxfFile.Open(bytes, length, stop), stop: stop, ofDxf: true);

        internal static DxfDatabase ParseState(string text) => new DxfDatabase(DxfFile.Parse(text), ofDxf: true);

        // The bytes a DWG was read into: a decomposition of annotative entities is put together as from a DWG.
        internal static DxfDatabase OpenDwg(byte[] bytes, int length, CancellationToken stop) =>
            new DxfDatabase(DxfFile.Open(bytes, length, stop), ofDwg: true, stop: stop);

        /// <summary>
        /// Lets the entities appended to blocks added in code be put into the file's records together, for as long as the
        /// returned scope lives: the pictures of 2 000 dimensions drawn anew, ten entities a block. The blocks added in code
        /// share one list of records, so that each entity put in alone moves all that stand after its block; held, they go in
        /// in one pass. What the drawing gives and saves is the same, byte for byte, as with no scope, whatever is done inside it:
        /// entities appended, erased, brought back by <see cref="UneraseObjects(IEnumerable{DxfEntity})"/>, moved, ordered, cloned, inserted or purged,
        /// blocks added, renamed or erased, the drawing read, audited or saved, so that a caller need not end the scope for
        /// any of them. A scope inside another does nothing. The drawing is for one thread while the scope lives, as a read
        /// may then put what is held in place.
        /// </summary>
        /// <returns>The scope; dispose it to end the holding.</returns>
        internal IDisposable PlaceTogether() => new Placing(File.BeginBulkPlace() ? File : null);

        private sealed class Placing : IDisposable
        {
            private DxfFile _file;

            internal Placing(DxfFile file) => _file = file;

            public void Dispose()
            {
                _file?.StopBulkPlace();
                _file = null;
            }
        }

        /// <summary>
        /// Opens a DXF file from its text, as <see cref="ToText"/> or <see cref="DxfWriter.ToString"/> gives it.
        /// </summary>
        /// <param name="text">The text of the file.</param>
        /// <returns>The drawing, its text kept as the bytes AutoCAD would have saved it in.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the text is null.</exception>
        /// <exception cref="FormatException">Thrown when the text is not a DXF, is binary, or is cut short; the message names the line.</exception>
        /// <remarks>
        /// A text of R2007 or later, or one all ASCII, is kept as UTF-8. A string is text already read, so one of an earlier
        /// version with letters beyond ASCII is kept in the code page its header names (<c>$DWGCODEPAGE</c>, ANSI_1252 where it
        /// names none), as AutoCAD would have saved it, each letter the page lacks as its escape, and what is changed is written
        /// so too: an MTEXT café Đ in a text of R2004 of the page ANSI_1252 is saved as caf, the byte E9 and <c>\U+0110</c>,
        /// which AutoCAD 2021 reads as café Đ. Saved as the UTF-8 of the string, as the library did before, AutoCAD 2021 read
        /// é as Ã© and refused a drawing with a layer of such a name. A file is best opened from its bytes all the same, which
        /// are kept as they are.
        /// </remarks>
        public static DxfDatabase Parse(string text) => new DxfDatabase(DxfFile.Parse(text), ofDxf: true, asFile: true);

        /// <summary>
        /// Saves the drawing to a path, replacing whatever is there: the bytes read where nothing was changed, and each record
        /// not changed, added or erased with its own bytes where something was; a face of a polyface mesh read with AcDbVertex
        /// before its AcDbFaceRecord, as GeometryHelper 13.0.0 and 13.1.0 wrote one and AutoCAD 2021 refuses, is written with its
        /// own marker alone, and a <c>Defpoints</c> layer read from R2000 on with group 290 missing or non-zero is written with
        /// group 290 = 0, as AutoCAD 2021 refuses a plotted Defpoints. A drawing that AutoCAD 2021 would crash on or discard
        /// for what it lacks (a section, a symbol table, a record a table must have or one a record names, a block, the root
        /// dictionary, the plot style of a layer, a handle, a subclass marker; in R12 the view data of a viewport and the
        /// layer extended data names) is written with it put in, and the drawing in the memory stays as it is: a file of a
        /// HEADER and one LINE in ENTITIES, which crashes AutoCAD, is saved with all six sections of a drawing and opens
        /// there. A <c>$HANDSEED</c> at which AutoCAD would find a handle in use is written above every handle. A file AutoCAD
        /// opens is left byte for byte while nothing is changed; changed, it is given what else it lacks.
        /// <see cref="Filename"/> is the path from then on, as AutoCAD's <c>SaveAs</c> makes it.
        /// <para>
        /// A path ending in <c>.dwg</c>, <c>.dwt</c> or <c>.dws</c>, letters of either case, is given a DWG, as
        /// <see cref="Dwg.DwgWriter.Write(DxfDatabase, string, string)"/> writes it, of the drawing's own version: AutoCAD 2021
        /// refuses a DXF of such a name (ErrorStatus 434). Every other path is given a DXF.
        /// </para>
        /// <para>
        /// The file is written beside the one at the path and put in its place when it is whole, so that a write that fails
        /// half way leaves the file that was there; one another program holds open without sharing its deletion is refused.
        /// </para>
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be written.</exception>
        /// <exception cref="NotSupportedException">Thrown for a DWG of a drawing of R12 to R14, which is not written; save it in
        /// a version by <see cref="Save(string, string)"/>. No file is made.</exception>
        public void Save(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (IsDwgName(path))
            {
                SaveDwg(path, DxfVersions.Name(DxfVersions.Number(File.Version)));
                return;
            }

            DxfFile written = Written();
            WriteWhole(path, stream => SaveFile(written, stream, File.HasSkippedHandles));
            _filename = Path.GetFullPath(path);
            WarnOfUnreadEntities();
        }

        // Windows takes the dots and spaces off the end of a name: "plan.dwg " is plan.dwg.
        private static bool IsDwgName(string path)
        {
            string extension = Path.GetExtension(path.TrimEnd(' ', '.'));
            return string.Equals(extension, ".dwg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".dwt", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".dws", StringComparison.OrdinalIgnoreCase);
        }

        // The bytes are all made before the file is opened, so that a drawing the writer refuses leaves the file as it was.
        private IReadOnlyList<string> SaveDwg(string path, string version)
        {
            byte[] bytes = Dwg.DwgWriter.ToDwg(this, version, out IDictionary<string, int> left);
            WriteWhole(path, stream => stream.Write(bytes, 0, bytes.Length));
            _filename = Path.GetFullPath(path);

            if (left.Count == 0)
            {
                return WithUnreadEntities(Array.Empty<string>());
            }

            string said =
                "Left out of the DWG: "
                + Counted(new SortedDictionary<string, int>(left, StringComparer.Ordinal))
                + ".";
            GeometryHelperLog.Warn("DxfDatabase: " + said);
            return WithUnreadEntities(new[] { said });
        }

        // Writes a file beside the one at the path and puts it in its place once it is whole: a disk that fills up half way
        // leaves the file that was there. Where the disk or the program that holds the file lets no file take its place (a
        // network share, a file open without leave to delete it), the whole file is copied over it.
        internal static void WriteWhole(string path, Action<Stream> write)
        {
            string whole = Path.GetFullPath(path);
            string beside = Path.Combine(Path.GetDirectoryName(whole), Path.GetRandomFileName());

            try
            {
                using (var file = new FileStream(beside, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(file);
                }

                if (System.IO.File.Exists(whole))
                {
                    try
                    {
                        System.IO.File.Replace(beside, whole, null);
                    }
                    catch (Exception e)
                        when (e is IOException || e is UnauthorizedAccessException || e is PlatformNotSupportedException
                        )
                    {
                        System.IO.File.Copy(beside, whole, true);
                    }
                }
                else
                {
                    System.IO.File.Move(beside, whole);
                }
            }
            finally
            {
                System.IO.File.Delete(beside);
            }
        }

        // The file a save in the drawing's own version writes.
        private DxfFile Written()
        {
            DxfFile file = Completed() ?? File;
            int version = DxfVersions.Number(File.Version);
            file = WithRoundTripData(file, version, false) ?? file;
            file = WithTableLines(file) ?? file;
            file = WithTableBreaks(file) ?? file;
            file = WithAnonymousNames(file, version) ?? file;
            return WithPeriodicSplines(file) ?? file;
        }

        /// <summary>
        /// Saves the drawing to a stream, where it stands, as <see cref="Save(string)"/> saves it to a path of a DXF: a stream has
        /// no name, and is given a DXF. <see cref="Dwg.DwgWriter.Write(DxfDatabase, Stream, string)"/> writes a DWG to one.
        /// </summary>
        /// <param name="stream">The stream; it is written to and left open.</param>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        public void Save(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            SaveFile(Written(), stream, File.HasSkippedHandles);
            WarnOfUnreadEntities();
        }

        /// <summary>
        /// The objects of the source DWG that were broken and are not in the drawing, how many of each type, by the DXF name of
        /// the type ("LINE" 1; "UNKNOWN" where the object does not even say its type), in ordinal order; empty for a drawing of
        /// a whole DWG, of a DXF, or made in code. A DXF or a DWG saved of the drawing holds none of them:
        /// <see cref="Dwg.DwgWriter.Write(DxfDatabase, string, string)"/> names them with what it left out, and a save in a version
        /// says them in what it returns.
        /// </summary>
        public IReadOnlyDictionary<string, int> BrokenObjects =>
            File.BrokenObjects ?? new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Gets what the reading of the drawing left out of it or mended, one entry for each object: of a DWG, the broken
        /// objects, those of types that are not read yet, and the data of its 3D solids where that could not be read; of a
        /// drawing opened by <c>Recover</c>, what the report says was fixed or lost too. Empty for a drawing read whole, for one
        /// opened from a DXF by <see cref="Open(string)"/>, which keeps every record, and for one made in code. Unlike
        /// <see cref="UnreadEntityCounts"/> it says what the reading did, and stays when the drawing is changed or saved.
        /// </summary>
        public IReadOnlyList<DxfUnread> Unread => File.ReadLosses ?? Array.Empty<DxfUnread>();

        // What a report of the reading says was left out or mended goes before what the reader of a DWG listed, and takes the
        // place of its entry of the same object.
        internal void TakeUnread(DxfRepairReport report)
        {
            var all = new List<DxfUnread>();
            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reasons = new HashSet<string>(StringComparer.Ordinal);

            foreach (DxfRepair repair in report.Repairs)
            {
                if (repair.IsFixed || repair.Kind == DxfRepairKind.LostData || repair.Kind == DxfRepairKind.Unreadable)
                {
                    all.Add(new DxfUnread(repair.ObjectType, repair.Handle, repair.Message));
                    reasons.Add(repair.Message);

                    if (repair.Handle != null)
                    {
                        handles.Add(repair.Handle);
                    }
                }
            }

            foreach (DxfUnread read in Unread)
            {
                if (!reasons.Contains(read.Reason) && (read.Handle == null || !handles.Contains(read.Handle)))
                {
                    all.Add(read);
                }
            }

            File.ReadLosses = all.Count > 0 ? all.AsReadOnly() : null;
        }

        /// <summary>
        /// The entities of the source DWG that are not read, how many of each class, in ordinal order; empty where there is
        /// none. A DXF saved of the drawing holds none of them; a DWG writes again those it can keep as the file holds them.
        /// Those of a block erased since are gone with it.
        /// </summary>
        public IReadOnlyDictionary<string, int> UnreadEntityCounts =>
            CountUnread(null) ?? new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// The entities of a source DWG that are not read, counted by class, and the groups of 2D constraints that are not, as
        /// where the drawing has associative surfaces: as sentences for one who saves a DXF, which holds none of them; null
        /// where there is none. The entities of a block erased since are gone with it.
        /// </summary>
        internal string UnreadEntities()
        {
            string named = CountedUnread(null);
            string broken = File.BrokenObjects == null ? null : Counted(File.BrokenObjects);
            string said =
                named == null ? null : "Entities of the DWG that are not read are left out of the DXF: " + named + ".";
            int groups = File.RawObjects?.Count(raw => raw.Name == "ACDBASSOC2DCONSTRAINTGROUP") ?? 0;

            if (groups > 0)
            {
                said =
                    (said == null ? string.Empty : said + " ")
                    + "Groups of 2D constraints of the DWG that are not read are left out of the DXF: "
                    + groups.ToString(CultureInfo.InvariantCulture)
                    + ".";
            }

            if (broken == null)
            {
                return said;
            }

            return (said == null ? string.Empty : said + " ")
                + "Broken objects of the DWG are left out: "
                + broken
                + ".";
        }

        /// <summary>
        /// The entities not read that the blocks keep, counted by class, as a sentence for one who copies the blocks into
        /// another drawing, which takes none of them; null where they keep none.
        /// </summary>
        internal string UnreadEntitiesNotCopied(IEnumerable<DxfBlockTableRecord> blocks)
        {
            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (File.RawObjects == null)
            {
                return null;
            }

            foreach (DxfBlockTableRecord block in blocks)
            {
                // A block of a drawing without handles, as one of R12 is, keeps nothing.
                if (block.Handle != null)
                {
                    owners.Add(HandleKey(block.Handle));
                }
            }

            string named = CountedUnread(owners);
            return named == null ? null : "Entities of the DWG that are not read are not copied: " + named + ".";
        }

        /// <summary>How many entities not read the block keeps: they are not among its entities.</summary>
        internal int UnreadEntityCount(DxfBlockTableRecord block) => File.UnreadEntityHandles(block.Handle)?.Count ?? 0;

        // "A 1, B 2"; null for none.
        private static string Counted(IReadOnlyDictionary<string, int> counts)
        {
            var named = new List<string>();

            foreach (KeyValuePair<string, int> pair in counts)
            {
                named.Add(pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture));
            }

            return named.Count == 0 ? null : string.Join(", ", named);
        }

        private string CountedUnread(HashSet<string> owners)
        {
            SortedDictionary<string, int> counts = CountUnread(owners);
            return counts == null ? null : Counted(counts);
        }

        // The classes of the entities not read and how many of each, those of the blocks given or of every block that is there.
        private SortedDictionary<string, int> CountUnread(HashSet<string> owners)
        {
            if (File.RawObjects == null)
            {
                return null;
            }

            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var blocks = new Dictionary<ulong, bool>();

            foreach (Dwg.DwgRawObject raw in File.RawObjects)
            {
                if (raw.Entity == null)
                {
                    continue;
                }

                if (!blocks.TryGetValue(raw.Owner, out bool there))
                {
                    string owner = raw.Owner.ToString("X", CultureInfo.InvariantCulture);
                    there = owners?.Contains(owner) ?? TryGetObject(owner, out _);
                    blocks.Add(raw.Owner, there);
                }

                if (there)
                {
                    counts.TryGetValue(raw.Name, out int count);
                    counts[raw.Name] = count + 1;
                }
            }

            return counts.Count == 0 ? null : counts;
        }

        /// <summary>
        /// What the drawing holds and the bytes of <see cref="SaveState(Stream)"/> do not, as it stands: what it keeps of its DWG
        /// without reading it, and the RGB of <c>$CECOLOR</c>, of which a DXF holds the index alone. A step of an undo list
        /// holds it beside those bytes, and gives it back to the drawing read from them after <see cref="CarryUnread"/>, so
        /// that what an edit took is back with an undo. It is never changed in place.
        /// </summary>
        internal object UnreadState
        {
            get
            {
                object unread =
                    File.FromDwg && File.Supports(1015) && !File.Supports(1018)
                        ? new OfDwg(File.RawObjects)
                        : (object)File.RawObjects;
                unread = File.CurrentTrueColor == null ? unread : new OfColor(File.CurrentTrueColor, unread);
                return File.Unfiled == null ? unread : new OfUnfiled(File.Unfiled, unread);
            }
            set
            {
                var unfiled = value as OfUnfiled;
                File.Unfiled = unfiled?.Handles;
                value = unfiled == null ? value : unfiled.Unread;
                var colored = value as OfColor;
                File.CurrentTrueColor = colored?.Color;
                object unread = colored == null ? value : colored.Unread;
                File.FromDwg |= unread is OfDwg;
                File.RawObjects = unread is OfDwg of ? of.Raw : (List<Dwg.DwgRawObject>)unread;
            }
        }

        // The state of a drawing with styles of references that are written only where used.
        private sealed class OfUnfiled
        {
            internal OfUnfiled(HashSet<string> handles, object unread)
            {
                Handles = handles;
                Unread = unread;
            }

            internal HashSet<string> Handles { get; }

            internal object Unread { get; }
        }

        // The state of a drawing whose current colour is a true colour.
        private sealed class OfColor
        {
            internal OfColor(DxfColor color, object unread)
            {
                Color = color;
                Unread = unread;
            }

            internal DxfColor Color { get; }

            internal object Unread { get; }
        }

        // The state of a drawing of R2000 opened from a DWG, which its bytes do not say it was.
        private sealed class OfDwg
        {
            internal OfDwg(List<Dwg.DwgRawObject> raw) => Raw = raw;

            internal List<Dwg.DwgRawObject> Raw { get; }
        }

        /// <summary>Drops the entities not read that the block keeps, which a new definition of the block replaces.</summary>
        internal void DropUnreadOf(DxfBlockTableRecord block)
        {
            ulong owner = Convert.ToUInt64(block.Handle, 16);
            ChangeUnread(raw => raw.Entity != null && raw.Owner == owner ? null : raw);
        }

        /// <summary>
        /// Gives a block the entities not read of another whose entities it takes, as when a layout takes the block of another:
        /// those it had go with what it held.
        /// </summary>
        internal void MoveUnreadOf(DxfBlockTableRecord from, DxfBlockTableRecord to)
        {
            ulong source = Convert.ToUInt64(from.Handle, 16);
            ulong target = Convert.ToUInt64(to.Handle, 16);

            if (source == target)
            {
                return;
            }

            ChangeUnread(raw =>
                raw.Entity == null ? raw
                : raw.Owner == source ? raw.OwnedBy(target)
                : raw.Owner == target ? null
                : raw
            );
        }

        /// <summary>Drops the entities not read that are on the layer, as AutoCAD's LAYDEL erases what is on it.</summary>
        internal void DropUnreadOnLayer(string layer)
        {
            ulong handle = Convert.ToUInt64(LayerTable[layer].Handle, 16);
            ChangeUnread(raw => raw.Entity != null && raw.Entity.Layer == handle ? null : raw);
        }

        /// <summary>Puts the entities not read that are on one layer on another, as AutoCAD's LAYMRG does.</summary>
        internal void MoveUnreadToLayer(string from, string to)
        {
            ulong source = Convert.ToUInt64(LayerTable[from].Handle, 16);
            ulong target = Convert.ToUInt64(LayerTable[to].Handle, 16);
            ChangeUnread(raw => raw.Entity != null && raw.Entity.Layer == source ? raw.OnLayer(target) : raw);
        }

        /// <summary>
        /// Scales the lengths the actions not read keep for the entity they make, as <see cref="DxfFile.ScaleSurfaceAction"/>
        /// does those of a DXF: a DWG keeps the network of its associative surfaces unread.
        /// </summary>
        internal void ScaleUnreadActionOf(ulong entity, double scale)
        {
            var actions = new HashSet<ulong>();

            foreach (Dwg.DwgRawObject raw in File.RawObjects ?? new List<Dwg.DwgRawObject>())
            {
                if (IsMaker(raw))
                {
                    actions.Add(raw.Owner);
                }
            }

            if (actions.Count == 0)
            {
                return;
            }

            ChangeUnread(raw =>
            {
                if (!actions.Contains(raw.Handle) && !actions.Contains(raw.Owner))
                {
                    return raw;
                }

                try
                {
                    return raw.WithLengthsScaled(scale);
                }
                catch (FormatException)
                {
                    return raw;
                }
            });

            bool IsMaker(Dwg.DwgRawObject raw)
            {
                try
                {
                    return raw.Makes(entity);
                }
                catch (FormatException)
                {
                    return false;
                }
            }
        }

        // A list of its own where anything changes, for the steps of an undo list share the one they were kept with.
        private void ChangeUnread(Func<Dwg.DwgRawObject, Dwg.DwgRawObject> change)
        {
            if (File.RawObjects == null)
            {
                return;
            }

            var changed = new List<Dwg.DwgRawObject>(File.RawObjects.Count);
            bool any = false;

            foreach (Dwg.DwgRawObject raw in File.RawObjects)
            {
                Dwg.DwgRawObject now = change(raw);
                any |= !ReferenceEquals(now, raw);

                if (now != null)
                {
                    changed.Add(now);
                }
            }

            if (any)
            {
                File.RawObjects = changed;
            }
        }

        private void WarnOfUnreadEntities()
        {
            string said = UnreadEntities();

            if (said != null)
            {
                GeometryHelperLog.Warn(said);
            }
        }

        // What a save in a version told, with the entities left out as not read and the groups of constraints an erasure took.
        private IReadOnlyList<string> WithUnreadEntities(IReadOnlyList<string> said)
        {
            string unread = UnreadEntities();
            int groups = File.ConstraintGroupsDropped;

            if (unread == null && groups == 0)
            {
                return said;
            }

            var all = new List<string>(said);

            if (unread != null)
            {
                GeometryHelperLog.Warn(unread);
                all.Add(unread);
            }

            if (groups > 0)
            {
                all.Add(
                    groups == 1
                        ? "1 group of 2D constraints is left out: an entity it held was erased."
                        : groups.ToString(CultureInfo.InvariantCulture)
                            + " groups of 2D constraints are left out: an entity each held was erased."
                );
            }

            return all;
        }

        /// <summary>
        /// Writes the drawing to a stream as a step of an undo list keeps it: as <see cref="Save(Stream)"/>, but the pointers to
        /// the objects kept as a DWG held them stay, so that the drawing read back from it, given those objects again by
        /// <see cref="CarryUnread"/>, saves a DWG that holds them still.
        /// </summary>
        /// <param name="stream">The stream; it is written to and left open.</param>
        internal void SaveState(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            SaveStateUnless(stream, default);
        }

        /// <summary>
        /// Gives this drawing, read from a state <see cref="SaveState(Stream)"/> wrote of <paramref name="from"/>, what that drawing holds
        /// and its DXF does not: the objects kept as the DWG it was opened from holds them and the handles of those not read,
        /// which no edit changes, so they are shared, not copied; and the RGB of <c>$CECOLOR</c>.
        /// </summary>
        /// <param name="from">The drawing the state is of.</param>
        internal void CarryUnread(DxfDatabase from)
        {
            if (from == null)
            {
                throw new ArgumentNullException(nameof(from));
            }

            File.CurrentTrueColor = from.File.CurrentTrueColor;
            File.Unfiled = from.File.Unfiled;
            File.FromDwg = from.File.FromDwg;
            File.RawObjects = from.File.RawObjects;
            File.MTextSizes = from.File.MTextSizes;
            File.JoinedTables = from.File.JoinedTables;
            File.BrokenObjects = from.File.BrokenObjects;
            File.ReadLosses = from.File.ReadLosses;
            File.SetSkippedHandles(from.File.SkippedHandles);

            // A copy read from a text of the drawing holds no note of what was written into it.
            List<string> written = from.File.Supports(1021)
                ? from.File.WrittenHandles("ACAD_TABLE", "TABLESTYLE")
                : null;
            File.CarriedHandles = written != null && written.Count > 0 ? written : File.CarriedHandles;
        }

        /// <summary>
        /// Saves the drawing to a path in a version of AutoCAD, as AutoCAD's <c>SaveAs(path, version)</c> does, replacing whatever
        /// is there: R12 (AC1009), R2000 (AC1015), R2004 (AC1018), R2007 (AC1021), R2010 (AC1024), R2013 (AC1027) or R2018
        /// (AC1032). The drawing
        /// in the memory stays as it is, of its own version; <see cref="Filename"/> is the path from then on.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="version">The version, as <see cref="Version"/> names it, letters of either case.</param>
        /// <returns>What could not be written in the version, a sentence each: the kinds left out and the kinds written another way;
        /// empty where nothing was. Of a DWG, one sentence that counts the objects left out.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path or the version is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the version is none of those seven.</exception>
        /// <exception cref="NotSupportedException">Thrown when the drawing is of R12 to R14 and the version is not its own: its
        /// records are not those of R2000 and later, and are saved as they are. Thrown too for a DWG of a version
        /// <see cref="Dwg.DwgWriter"/> does not write (R12 among them), with its message; no file is made.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be written.</exception>
        /// <remarks>
        /// <para>
        /// A path ending in <c>.dwg</c>, <c>.dwt</c> or <c>.dws</c> is given a DWG of the version, as <see cref="Save(string)"/>
        /// says; what follows is said of a DXF.
        /// </para>
        /// <para>
        /// A drawing saved in its own version is written as <see cref="Save(string)"/> writes it, byte for byte. Saved in another,
        /// every kind of entity and object stays, as AutoCAD keeps them when it saves an older version, with the groups the version
        /// has: the header variables, the true colours and transparency before R2004, the background of an MTEXT, the gradient of
        /// a hatch, the lighting of a viewport and the other groups a later version brought are left out, and the counts of each
        /// class of objects, which AutoCAD opens no drawing from R2004 on without, are made. A drawing of R2000 saved as R2018
        /// is given what R2018 writes that it did not hold, and no more.
        /// </para>
        /// <para>
        /// What cannot be given the form of the older version is left out or written another way, and said in the result: a table,
        /// whose cells are in a form of their own on either side of R2007, is written as the block it is drawn with; the visual
        /// styles, which have a form of their own in each version but R2013 and R2018, are left out, and AutoCAD makes its own
        /// on opening; the ACIS body of a solid of R2013 or later, binary, cannot be written as the text of R2010 and before (a REGION it can: its body is read and written again for each version, SAT text up to R2010 and the data store from R2013); the
        /// columns of an MTEXT and the lines of an attribute, which R2018 holds in an object embedded in it, are written as R2013
        /// writes them. Text beyond the code page of a drawing before R2007 is written as the escapes <c>\U+XXXX</c>, as
        /// <see cref="Parse(string)"/> keeps it.
        /// </para>
        /// <para>
        /// R12 has no objects, no classes, no layouts beyond one paper space, no handles but those of its entities, and a few of the
        /// kinds of entity: it is written as AutoCAD 2021 writes one drawing as R12. The header, the tables (no block records, no
        /// handles, no extended data, names as R12 holds them, a TrueType font named txt, a dimension style with every value) and the
        /// groups of each entity are those of R12; the spaces are the blocks <c>$MODEL_SPACE</c> and <c>$PAPER_SPACE</c>; a viewport
        /// keeps its view in its extended data (ACAD MVIEW). What R12 lacks is broken into what it holds: an LWPOLYLINE is a POLYLINE,
        /// an ellipse (129 vertices) and a spline (128) a 3D POLYLINE, a ray and an infinite line a LINE to the extents of the
        /// drawing; an MTEXT (its words laid out in the <see cref="FontSearchPath"/> of the drawing, so that a long one is wrapped as
        /// AutoCAD wraps it), a pattern HATCH, a LEADER, a MULTILEADER, an MLINE, a table, a MESH (its edges) and a HATCH filled
        /// solid or with a gradient (its SOLIDs, one colour for a gradient) are the entities they break into, and a 3DSOLID and a
        /// REGION the lines, circles, arcs, points and 3D polylines of the edges of their faces (a box 40 by 30 by 20 is 24 LINEs; an
        /// edge that is a spline is left out), in a block <c>*U</c> or <c>*X</c> numbered on in the order of the handles, where they
        /// stood in a space and where they stood in a block alike (a ray and an infinite line in a block are a LINE of no length); the INSERT is on
        /// the current layer and in the current colour of the drawing, and that of a hatch holds the hatch as R14 did in its extended
        /// data (ACAD HATCH, R14_HATCH_DATA), that of a multileader its version (ACAD_MLEADERVER). A dynamic
        /// block is written as the anonymous block <c>*U</c> AutoCAD gives it, and a name R12 does not allow is an underscore for
        /// each character it does not and cut to 26 characters (31 for an <c>APPID</c>, cutting to 26 when longer). A TOLERANCE, a WIPEOUT, an IMAGE, an underlay, an OLE frame and the
        /// layouts beyond the first are left out, and said.
        /// </para>
        /// </remarks>
        public IReadOnlyList<string> Save(string path, string version)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (version != null && IsDwgName(path))
            {
                return SaveDwg(path, version);
            }

            DxfFile converted = Converted(
                version,
                out IReadOnlyList<string> said,
                out byte[] raw,
                out int length,
                out bool filterSkipped
            );

            if (raw != null)
            {
                WriteWhole(path, stream => stream.Write(raw, 0, length));
            }
            else
            {
                WriteWhole(path, stream => SaveFile(converted ?? File, stream, filterSkipped));
            }

            _filename = Path.GetFullPath(path);

            return WithUnreadEntities(said);
        }

        /// <summary>
        /// Saves the drawing to a stream, where it stands, in a version of AutoCAD, as <see cref="Save(string, string)"/> saves it
        /// to a path of a DXF: a stream is given a DXF.
        /// </summary>
        /// <param name="stream">The stream; it is written to and left open.</param>
        /// <param name="version">The version, as <see cref="Version"/> names it.</param>
        /// <returns>What could not be written in the version, a sentence each; empty where nothing was.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream or the version is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the version is none of those seven.</exception>
        /// <exception cref="NotSupportedException">Thrown when the drawing is of R12 to R14 and the version is not its own.</exception>
        public IReadOnlyList<string> Save(Stream stream, string version)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            DxfFile converted = Converted(
                version,
                out IReadOnlyList<string> said,
                out byte[] raw,
                out int length,
                out bool filterSkipped
            );

            if (raw != null)
            {
                stream.Write(raw, 0, length);
            }
            else
            {
                SaveFile(converted ?? File, stream, filterSkipped);
            }

            return WithUnreadEntities(said);
        }

        private void SaveFile(DxfFile file, Stream stream, bool filterSkipped)
        {
            file = file.AsRead();

            if (filterSkipped)
            {
                file.SaveWithoutSkipped(stream, File.SkippedHandles);
            }
            else
            {
                file.Save(stream);
            }
        }

        /// <summary>
        /// The file of this drawing in another version, as a save into it would write it, under the same handles: what a copy
        /// into a drawing of that version reads the objects from where their layout differs.
        /// </summary>
        internal DxfFile InVersion(string version)
        {
            DxfFile converted = Converted(version, out _, out byte[] raw, out int length, out _, false, true);
            return converted ?? (raw != null ? DxfFile.OpenText(raw, length) : File);
        }

        /// <summary>
        /// The drawing in the version, as a file of its own; null where it is the drawing's own version, which is saved as it
        /// stands. Where the bytes the converter writes are the file as it is saved (they are, but for a drawing with a polyface
        /// mesh, which reading them again would mend, one saved as R12, and one with letters beyond ASCII in a version before R2007,
        /// whose bytes are not those of its text) they are given as <paramref name="raw"/>
        /// and no file is made of them.
        /// </summary>
        private DxfFile Converted(
            string version,
            out IReadOnlyList<string> said,
            out byte[] raw,
            out int length,
            out bool filterSkipped,
            bool asSaved = true,
            bool keepMaterials = false
        )
        {
            raw = null;
            length = 0;
            filterSkipped = false;

            if (version == null)
            {
                throw new ArgumentNullException(nameof(version));
            }

            int target = DxfVersions.Number(version);

            if (!DxfVersions.IsWritten(target))
            {
                throw new ArgumentException(
                    "A drawing is saved as AC1009 (R12), AC1015 (R2000), AC1018, AC1021, AC1024, AC1027 or AC1032 (R2018); "
                        + version
                        + " is none of them.",
                    nameof(version)
                );
            }

            said = Array.Empty<string>();
            int source = DxfVersions.Number(File.Version);

            if (source == target)
            {
                filterSkipped = target != DxfVersions.R12 && File.HasSkippedHandles;

                if (Whole() != null && !_seedAlone)
                {
                    said = new[] { WholeSaid };
                }

                List<KeyValuePair<string, string>> none = File.ModelersWithoutData();

                if (target != DxfVersions.R12 && none.Count > 0)
                {
                    said = said.Concat(new[] { ModelersSaid(none) }).ToArray();
                }

                DxfFile same = Completed(target);
                same = asSaved ? WithRoundTripData(same ?? File, target, false) ?? same : same;
                DxfFile lined = same ?? File;
                same = (asSaved ? WithTableLines(lined) : null) ?? same;
                same = (asSaved ? WithTableBreaks(same ?? File) : null) ?? same;
                same = (asSaved ? WithAnonymousNames(same ?? File, target) : null) ?? same;
                return (asSaved && target != DxfVersions.R12 ? WithPeriodicSplines(same ?? File) : null) ?? same;
            }

            DxfFile completed = Completed(target == DxfVersions.R12 ? target : 1032, false, target);
            DxfFile input = completed ?? File;
            input = (asSaved ? input.Database?.WithColumnsInRecords(input, target) : null) ?? input;
            input = (asSaved ? WithRoundTripData(input, target, false) : null) ?? input;
            input = (asSaved ? WithTableLines(input) : null) ?? input;
            input = (asSaved ? WithTableBreaks(input) : null) ?? input;
            input = (asSaved && target < 1021 ? input.Database?.WithShownWeights(input) : null) ?? input;
            input = (asSaved ? WithAnonymousNames(input, target) : null) ?? input;
            input = (asSaved && target != DxfVersions.R12 ? WithPeriodicSplines(input) : null) ?? input;
            string inputText =
                target != DxfVersions.R12 && File.HasSkippedHandles
                    ? input.ToTextWithoutSkipped(File.SkippedHandles)
                    : input.ToText();

            var told = new List<string>();

            if (Whole() != null && !_seedAlone)
            {
                told.Add(WholeSaid);
            }

            List<KeyValuePair<string, string>> empty = File.ModelersWithoutData(target);

            if (target != DxfVersions.R12 && empty.Count > 0)
            {
                told.Add(ModelersSaid(empty));
            }

            // The converter writes the bytes the file keeps of its text where it can, not a text that is encoded again.
            byte[] bytes = DxfVersionConverter.ConvertToBytes(
                inputText,
                target,
                told,
                FontSearchPath,
                out int bytesLength,
                out string text,
                out bool whole,
                keepMaterials
            );
            said = told.AsReadOnly();
            GeometryHelperLog.Info(
                "DxfDatabase: saved as "
                    + DxfVersions.Name(target)
                    + " from "
                    + (File.Version ?? "no version")
                    + (told.Count == 0 ? "." : ": " + string.Join(" ", told))
            );

            if (bytes != null && whole)
            {
                raw = bytes;
                length = bytesLength;
                return null;
            }

            return bytes != null ? DxfFile.OpenText(bytes, bytesLength) : DxfFile.Parse(text);
        }

        /// <summary>
        /// Gets the text of the drawing as it stands in the memory, read as <see cref="DxfReader"/> reads it from its bytes: UTF-8
        /// from R2007 on, the code page of its header before, the mark of UTF-8 at its start left out.
        /// </summary>
        /// <returns>The text, its line ends as the file has them.</returns>
        /// <remarks>
        /// This is the drawing itself, not the file <see cref="Save(string)"/> writes of it: a save adds what AutoCAD 2021 wants
        /// in a file and the drawing in the memory does not hold (the TABLECONTENT of a table made in code, a multiline attribute
        /// split into its ACAD_MLATT form before R2018) and leaves out the pointers to the objects of a DWG that were not read.
        /// The text read again with <see cref="Parse(string)"/> is the drawing as it is, which is what a copy of it wants: a
        /// periodic spline is written in the periodic form, as a save writes it, its clamped record being one AutoCAD 2021 reads
        /// as not periodic. A
        /// text written to a file by hand may also lack what AutoCAD 2021 opens a file with, where the file read lacked it:
        /// <see cref="Save(string)"/> puts that in, this does not.
        /// </remarks>
        public string ToText()
        {
            DxfFile file = File.InPeriodicForm() ?? File;

            return file.AsRead().ToText();
        }

        #endregion

        #region What the drawing is

        /// <summary>
        /// Gets the version of AutoCAD the file is written for (<c>$ACADVER</c>), such as <c>AC1015</c> for R2000; null where the
        /// file does not say.
        /// </summary>
        public string Version => File.Version;

        /// <summary>
        /// Gets the code page the text of the file is read in: <c>UTF-8</c> for a file of R2007 or later, else the page its header
        /// names (<c>$DWGCODEPAGE</c>) as <c>ANSI_</c> and its number, <c>ANSI_1252</c> where it names none.
        /// </summary>
        public string CodePage => File.CodePage;

        /// <summary>
        /// Gets what was said of reading the text of the file, each a sentence: a file before R2007 whose text is UTF-8, or one
        /// in a code page the runtime has not. Empty for most files.
        /// </summary>
        public IReadOnlyList<string> Warnings => File.Warnings;

        /// <summary>
        /// Gets what the last copy of another drawing's objects into this one left behind, each a sentence: an
        /// <c>Insert</c>, a <c>BindXref</c>, a <c>WblockCloneObjects</c> into this drawing, or an entity appended that brought
        /// blocks with it.
        /// A 3DSOLID, REGION, BODY or surface this drawing's version cannot be given is left out so, as a save in that version
        /// leaves it out, and said with its count: "Left out of the copy, which AC1024 cannot hold as it is: NURBSURFACE 1.";
        /// so are the entities a DWG holds that were not read, and the surfaces an <c>Insert</c> cannot move. Empty where nothing
        /// was left.
        /// </summary>
        public IReadOnlyList<string> CopyWarnings { get; internal set; } = new string[0];

        /// <summary>
        /// Gets model space, as AutoCAD's block <c>*Model_Space</c>: the entities of the ENTITIES section not in paper space,
        /// those appended after them. It stands for its BLOCK_RECORD (its BLOCK <c>$MODEL_SPACE</c> in a file of R12) from the
        /// moment the drawing is opened, with its handle, owner and extended data.
        /// </summary>
        public DxfBlockTableRecord ModelSpace => _model;

        /// <summary>
        /// Gets paper space, as AutoCAD's block <c>*Paper_Space</c>: the entities of the ENTITIES section in paper space (group
        /// 67 of 1), those of the layout last shown. Those of the other layouts are in the blocks <c>*Paper_Space0</c> and on.
        /// It stands for its records from the moment the drawing is opened, as <see cref="ModelSpace"/> does.
        /// </summary>
        public DxfBlockTableRecord PaperSpace => _paper;

        /// <summary>Gets the block table: model space, paper space and every block, as <see cref="DxfBlockTable"/> says.</summary>
        public DxfBlockTable BlockTable => _blockTable;

        /// <summary>Gets the layer table, as <see cref="DxfLayerTable"/> says.</summary>
        public DxfLayerTable LayerTable =>
            _layerTable ?? (_layerTable = new DxfLayerTable(File, File.TableItem("LAYER")));

        /// <summary>Gets the text style table, read, as <see cref="DxfTextStyleTable"/> says.</summary>
        public DxfTextStyleTable TextStyleTable =>
            _textStyleTable ?? (_textStyleTable = new DxfTextStyleTable(File, File.TableItem("STYLE")));

        /// <summary>
        /// Gets the dimension style table of the drawing, as AutoCAD's <c>DimStyleTableId</c> gives its id: the styles of its
        /// DIMSTYLE records, as <see cref="DxfDimStyleTable"/> says.
        /// </summary>
        public DxfDimStyleTable DimStyleTable =>
            _dimStyleTable ?? (_dimStyleTable = new DxfDimStyleTable(File, File.TableItem("DIMSTYLE")));

        /// <summary>Gets the linetype table, as <see cref="DxfLinetypeTable"/> says.</summary>
        public DxfLinetypeTable LinetypeTable =>
            _linetypeTable ?? (_linetypeTable = new DxfLinetypeTable(File, File.TableItem("LTYPE")));

        #endregion

        #region The header

        /// <summary>
        /// Gets a variable of the header by its name, as the file writes it: the groups after its group 9, <c>$INSUNITS</c> of
        /// millimetres the one group 70 of value <c>4</c>, <c>$EXTMIN</c> its groups 10, 20 and 30; as last given where it is
        /// given twice. After a change, as the drawing would be saved, <c>$HANDSEED</c> and the extents set as the change needs.
        /// </summary>
        /// <param name="name">The name of the variable, its $ in front: <c>$INSUNITS</c>.</param>
        /// <returns>The groups, a new list; null where the header has no such variable.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        public IReadOnlyList<DxfTypedValue> GetHeader(string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            return File.HeaderOf(name.Trim());
        }

        /// <summary>
        /// Sets a variable of the header, as the system variables of AutoCAD are set: its groups given in the place of its own,
        /// each value in place where the codes are as they were, every other byte of the header kept; added at the end of the
        /// header where it has no such variable. Groups the same as the variable's change nothing.
        /// </summary>
        /// <param name="name">The name of the variable, its $ in front: <c>$LTSCALE</c>.</param>
        /// <param name="groups">The groups after its group 9: <c>new DxfTypedValue(40, "2")</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when the name or the groups are null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name does not begin with $, no group is given, or a group is of
        /// code 0 or 9, which would end the variable.</exception>
        /// <exception cref="InvalidOperationException">Thrown for <c>$ACADVER</c>, <c>$DWGCODEPAGE</c> and <c>$HANDSEED</c>, which
        /// the file keeps itself, and for a file with no HEADER section.</exception>
        public void SetHeader(string name, params DxfTypedValue[] groups)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (groups == null)
            {
                throw new ArgumentNullException(nameof(groups));
            }

            name = name.Trim();
            DxfTypedValue.CheckSingleLine(name, nameof(name));

            if (!name.StartsWith("$", StringComparison.Ordinal) || name.Length < 2)
            {
                throw new ArgumentException(
                    "The name of a variable of the header begins with $: '" + name + "' does not.",
                    nameof(name)
                );
            }

            if (groups.Length == 0)
            {
                throw new ArgumentException("A variable of the header is given one group or more.", nameof(groups));
            }

            foreach (DxfTypedValue group in groups)
            {
                if (group.Value == null || group.TypeCode == 0 || group.TypeCode == 9)
                {
                    throw new ArgumentException(
                        "A variable of the header has no group 0 or 9, which would end it.",
                        nameof(groups)
                    );
                }
            }

            string upper = name.ToUpperInvariant();

            if (upper == "$ACADVER" || upper == "$DWGCODEPAGE" || upper == "$HANDSEED")
            {
                throw new InvalidOperationException(
                    "The variable " + name + " is the file's to keep: it is set as the file is saved."
                );
            }

            File.SetHeader(upper, groups);
        }

        /// <summary>
        /// Gets or sets the layer new entities are drawn on (<c>$CLAYER</c>), as AutoCAD's <c>Clayer</c> names it: <c>0</c> where
        /// the header gives none.
        /// </summary>
        /// <value>Set, the name of a layer: one the layer table does not list is added to it, as <see cref="DxfEntity.Layer"/> adds one.</value>
        /// <exception cref="ArgumentNullException">Thrown when the name set is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the name set is one AutoCAD does not take: with a | in it, one the
        /// drawing has no layer of its own of.</exception>
        public string Clayer
        {
            get
            {
                string name = DxfReader.NameOf(First("$CLAYER", 8) ?? string.Empty);
                return name.Length == 0 ? "0" : name;
            }
            set
            {
                if (value == null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                if (!string.Equals(value, Clayer, StringComparison.Ordinal))
                {
                    if (!File.TakesBarName("LAYER", value))
                    {
                        DxfSymbolTable.CheckName(value, nameof(value));
                    }

                    File.LayerNeeded(value);
                    File.SetHeader("$CLAYER", new[] { new DxfTypedValue(8, value) });
                }
            }
        }

        /// <summary>
        /// Gets or sets the unit the drawing is in (<c>$INSUNITS</c>), as AutoCAD's <c>Insunits</c>: <see cref="DxfUnits.Millimeters"/>
        /// for a drawing in millimetres; <see cref="DxfUnits.Undefined"/> where the header gives none. The coordinates are not
        /// scaled by it.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the unit set is not one of <see cref="DxfUnits"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when set in a file older than R2000 (AC1015), which has no <c>$INSUNITS</c>.</exception>
        public DxfUnits Insunits
        {
            get =>
                int.TryParse(
                    First("$INSUNITS", 70)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int units
                )
                && units >= 0
                && units <= 24
                    ? (DxfUnits)units
                    : DxfUnits.Undefined;
            set
            {
                if ((int)value < 0 || (int)value > 24)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "A unit is one of DxfUnits, 0 to 24.");
                }

                if (value != Insunits)
                {
                    File.Requires(1015, "$INSUNITS", "R2000 (AC1015)");
                    File.SetHeader(
                        "$INSUNITS",
                        new[] { new DxfTypedValue(70, ((int)value).ToString(CultureInfo.InvariantCulture)) }
                    );
                }
            }
        }

        /// <summary>
        /// Gets or sets the least corner of the box the drawing's model space fills (<c>$EXTMIN</c>), as AutoCAD's <c>Extmin</c>;
        /// the origin where the header gives none. It grows to hold what is appended or moved, each axis on its own, an INSERT
        /// by what it places (one that places nothing, its block not defined, an external reference, a layout's block or past
        /// <see cref="DxfReadOptions.MaxPlacedEntities"/>, leaving it as it is), and an erase does not shrink it, as AutoCAD
        /// leaves it until it zooms to the extents. Extents left
        /// empty, as the 1E+20 above -1E+20 of a drawing ezdxf has not measured, become the box of what is appended or moved: a
        /// line from (5000, -4000, 0) to (5100, -3900, 10) makes this (5000, -4000, 0).
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        public GeoPoint3 Extmin
        {
            get => Point("$EXTMIN");
            set => SetPoint("$EXTMIN", value);
        }

        /// <summary>
        /// Gets or sets the greatest corner of the box the drawing's model space fills (<c>$EXTMAX</c>), as AutoCAD's
        /// <c>Extmax</c>; the origin where the header gives none.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a coordinate set is not a finite number.</exception>
        public GeoPoint3 Extmax
        {
            get => Point("$EXTMAX");
            set => SetPoint("$EXTMAX", value);
        }

        /// <summary>
        /// Gets the handle the next object added to the drawing is given at least (<c>$HANDSEED</c>), as AutoCAD's
        /// <c>Handseed</c>, in hexadecimal; null where the header gives none. The file sets it above every handle it gives.
        /// </summary>
        public string Handseed => First("$HANDSEED", 5)?.Trim();

        /// <summary>The value of the first group of a code of a variable of the header; null where there is none.</summary>
        private string First(string name, int code)
        {
            IReadOnlyList<DxfTypedValue> groups = File.HeaderOf(name);

            if (groups != null)
            {
                foreach (DxfTypedValue group in groups)
                {
                    if (group.TypeCode == code)
                    {
                        return group.Value;
                    }
                }
            }

            return null;
        }

        private GeoPoint3 Point(string name)
        {
            double[] values = new double[3];

            for (int i = 0; i < 3; i++)
            {
                values[i] =
                    Numbers.TryRead(First(name, 10 + 10 * i), out double value) && Guard.IsFinite(value) ? value : 0.0;
            }

            return new GeoPoint3(values[0], values[1], values[2]);
        }

        private void SetPoint(string name, GeoPoint3 value)
        {
            if (!value.IsValid)
            {
                throw new ArgumentException(
                    "A point has to be of finite numbers: " + value + " is not.",
                    nameof(value)
                );
            }

            GeoPoint3 now = Point(name);

            if (
                BitConverter.DoubleToInt64Bits(value.X) == BitConverter.DoubleToInt64Bits(now.X)
                && BitConverter.DoubleToInt64Bits(value.Y) == BitConverter.DoubleToInt64Bits(now.Y)
                && BitConverter.DoubleToInt64Bits(value.Z) == BitConverter.DoubleToInt64Bits(now.Z)
            )
            {
                return;
            }

            File.SetHeader(
                name,
                new[]
                {
                    new DxfTypedValue(10, Numbers.Exact(value.X + 0.0)),
                    new DxfTypedValue(20, Numbers.Exact(value.Y + 0.0)),
                    new DxfTypedValue(30, Numbers.Exact(value.Z + 0.0)),
                }
            );
        }

        #endregion
    }
}
