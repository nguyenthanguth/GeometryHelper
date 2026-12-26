using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// Reads a DWG file as the drawing its DXF would give: the same <see cref="DxfDocument"/> that
    /// <see cref="DxfReader"/> makes and the same <see cref="DxfDatabase"/> that <see cref="DxfDatabase.Open(string)"/>
    /// opens, so everything that works on a DXF works on a DWG.
    /// </summary>
    /// <remarks>
    /// <para>
    /// DWG files of AC1015 (AutoCAD 2000), AC1018 (AutoCAD 2004), AC1021 (AutoCAD 2007), AC1024 (AutoCAD 2010), AC1027
    /// (AutoCAD 2013) and AC1032 (AutoCAD 2018 and later) are read. A file of another version, R14 and older among them,
    /// or one protected by a password, is refused with a <see cref="NotSupportedException"/> that names the version.
    /// </para>
    /// <para>
    /// The file is turned, in memory, into the DXF that says the same, record for record with the handles of the file:
    /// the header variables, the classes, the nine tables, the blocks, the entities and the objects. Read are LINE, POINT,
    /// CIRCLE, ARC, ELLIPSE, SPLINE, RAY, XLINE, LWPOLYLINE, the 2D and 3D POLYLINE with their vertices, the polygon and
    /// polyface mesh, TEXT, MTEXT, ATTDEF, INSERT, alone or as an array, with its ATTRIBs, SOLID, TRACE, 3DFACE, SHAPE,
    /// DIMENSION, ARC_DIMENSION, LARGE_RADIAL_DIMENSION, VIEWPORT, HATCH, LEADER, MULTILEADER, TOLERANCE, MLINE, OLE2FRAME, IMAGE, WIPEOUT and ACAD_TABLE, and of the objects
    /// DICTIONARY, XRECORD, LAYOUT, GROUP, MLINESTYLE, MLEADERSTYLE, TABLESTYLE, MATERIAL, VISUALSTYLE, the detail and
    /// section view styles, the FIELD and FIELDLIST of fields, the SORTENTSTABLE of the draw order, the CELLSTYLEMAP of a
    /// table style of AutoCAD 2000 to 2007, the data of a dynamic block of a linear parameter and a stretch action, the DATALINK of a table
    /// linked to data and the small ones a new drawing holds (see the guide for the full list); the ACIS data of
    /// the solids comes as SAT text to AutoCAD 2010, turned from the SAB AutoCAD keeps from AutoCAD 2004 into the SAT
    /// AutoCAD writes of it, and from AutoCAD 2013 from the data store of the file as the section ACDSDATA; each with its
    /// layer, linetype, colour, lineweight, owner, reactors, extension dictionary and extended data. A SHAPE is named
    /// from the file of shapes of its style where <see cref="DxfReadOptions.SupportFolders"/> holds it, and else gives
    /// its number (group 70), as AutoCAD writes a shape whose file it does not find. An OLE2FRAME comes as the DXF of AutoCAD writes it, its binary in the groups 310, so that it is read as a <see cref="DxfOle2Frame"/>. The preview image of the file, where
    /// it holds a picture, comes as the section THUMBNAILIMAGE of the DXF, last. The types not read yet (those AutoCAD
    /// 2021's own sample drawings hold are the other objects of dynamic blocks and of associative dimensions; and there are
    /// the proxies) are left out and counted by type in one Debug line of
    /// <see cref="GeometryHelperLog"/>; an entity among them is named again, with its count, where the drawing is saved
    /// without it. An object of a class that is not read, such as the <c>VLO-VL_U</c> of
    /// <c>vlax-ldata-put</c>, or an entity of one, such as a surface, is no part of the DXF, but the drawing <see cref="Open(string)"/> gives keeps it, and
    /// <see cref="DwgWriter"/> writes it again in the version read, or, where the file read is of R2013 or R2018, in either of
    /// the two; the records of <c>vlax-ldata-put</c> are written in R2010 as well, and from it.
    /// </para>
    /// <para>
    /// The check sums of the file are checked. A wrong one in the file header, the header variables, the classes or the
    /// object map, or from AutoCAD 2004 in a page of the file (from AutoCAD 2007 to 2009 its CRCs of 64 bits), refuses the file with a <see cref="FormatException"/>, and
    /// so does a file cut short there; one object
    /// with a wrong check sum, or that cannot be decoded, is left out, the others are read, and a Warn line counts them.
    /// </para>
    /// <code>
    /// DxfDocument drawing = DwgReader.Read("plan.dwg", new DxfReadOptions { PlanAs2D = true });
    /// DxfDatabase database = DwgReader.Open("plan.dwg");
    /// </code>
    /// </remarks>
    public static class DwgReader
    {
        /// <summary>
        /// Reads a DWG file from a path into the library's shapes, as <see cref="DxfReader.Read(string, DxfReadOptions)"/>
        /// reads its DXF.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="options">How to read it; null reads it with the defaults of <see cref="DxfReadOptions"/>.</param>
        /// <returns>The entities of the file and what it says of itself.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DWG, is cut short, or has a wrong check sum where nothing can be read past it.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read; the message names it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        public static DxfDocument Read(string path, DxfReadOptions options = null)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            return Read(File.ReadAllBytes(path), options);
        }

        /// <summary>
        /// Reads a DWG file from a stream, from where the stream stands to its end.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <param name="options">How to read it; null reads it with the defaults of <see cref="DxfReadOptions"/>.</param>
        /// <returns>The entities of the file and what it says of itself.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, is cut short, or has a wrong check sum where nothing can be read past it.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read; the message names it.</exception>
        public static DxfDocument Read(Stream stream, DxfReadOptions options = null) => Read(BytesOf(stream), options);

        /// <summary>
        /// Opens a DWG file from a path as a drawing database, as <see cref="DxfDatabase.Open(string)"/> opens its DXF.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <returns>The drawing. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DWG, is cut short, or has a wrong check sum where nothing can be read past it.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read; the message names it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        public static DxfDatabase Open(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            return Open(File.ReadAllBytes(path), null);
        }

        /// <summary>
        /// Opens a DWG file from a path as a drawing database, its SHAPEs named from the files of shapes in the folders of
        /// <see cref="DxfReadOptions.SupportFolders"/>.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="options">
        /// How to read it: of the options, the database reads <see cref="DxfReadOptions.SupportFolders"/>; null opens it as
        /// <see cref="Open(string)"/> does.
        /// </param>
        /// <returns>The drawing. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the path is null.</exception>
        /// <exception cref="FormatException">Thrown when the file is not a DWG, is cut short, or has a wrong check sum where nothing can be read past it.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read; the message names it.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        public static DxfDatabase Open(string path, DxfReadOptions options)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            return Open(File.ReadAllBytes(path), options);
        }

        /// <summary>
        /// Opens a DWG file from a stream, from where the stream stands to its end, as a drawing database.
        /// </summary>
        /// <param name="stream">The stream; it is read to its end and left open.</param>
        /// <returns>The drawing. It has no file name of its own, and saving it writes a DXF.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the stream is null.</exception>
        /// <exception cref="FormatException">Thrown when the data is not a DWG, is cut short, or has a wrong check sum where nothing can be read past it.</exception>
        /// <exception cref="NotSupportedException">Thrown when the DWG is of a version that is not read; the message names it.</exception>
        public static DxfDatabase Open(Stream stream) => Open(BytesOf(stream), null);

        /// <summary>
        /// Opens a DWG file from a path as <see cref="Open(string, DxfReadOptions)"/> does, how far it has got told to
        /// <paramref name="progress"/> as a share from 0 to 1, in thousandths, never going back, and 1 once opened: the DWG
        /// made into its DXF to 0.9, that DXF read to 1.
        /// </summary>
        internal static DxfDatabase Open(string path, DxfReadOptions options, IProgress<double> progress) =>
            Open(path, options, progress, CancellationToken.None);

        /// <summary>
        /// Opens a DWG file as <see cref="Open(string, DxfReadOptions, IProgress{double})"/> does, giving it up when a token
        /// says so: the token is looked at as the file's pages are unpacked, as its objects are read and written as DXF, and
        /// as the walk over that DXF goes, so that a stop is answered in milliseconds and not at the end of the reading.
        /// </summary>
        /// <exception cref="OperationCanceledException">Thrown when the token is stopped before the file is read.</exception>
        internal static DxfDatabase Open(
            string path,
            DxfReadOptions options,
            IProgress<double> progress,
            CancellationToken stop
        )
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            stop.ThrowIfCancellationRequested();
            ProgressSteps steps = ProgressSteps.Of(progress);
            steps?.Within(0.0, 0.9);
            byte[] dxf = ToDxfBuffer(
                File.ReadAllBytes(path),
                out int length,
                out DxfColor currentColor,
                out HashSet<ulong> skippedHandles,
                out List<DwgRawObject> rawObjects,
                out IReadOnlyDictionary<string, int> brokenObjects,
                out int isolines,
                out Dictionary<ulong, DwgMTextSize> textSizes,
                options?.SupportFolders,
                steps,
                stop
            );
            steps?.Within(0.9, 1.0);
            steps?.Stage(0.0, 1.0);

            // The bytes are the DXF's own from here, made for it alone: no copy of them is made to read them.
            DxfDatabase database = DxfDatabase.OpenDwg(dxf, length, stop);
            database.File.CurrentTrueColor = currentColor;
            database.File.SetSkippedHandles(skippedHandles);
            database.File.RawObjects = rawObjects;
            database.File.BrokenObjects = brokenObjects;
            database.File.DwgIsolines = isolines;
            database.File.MTextSizes = textSizes;
            DwgMTextSize.Keep(database, textSizes);
            database.File.FromDwg = true;
            steps?.Done();
            return database;
        }

        /// <summary>
        /// The DXF that <see cref="ToDxf"/> gives, in the array it was written in, which may be longer than the DXF is: it is
        /// <paramref name="length"/> bytes long. A drawing opened from it holds the array as its own, so one that is made
        /// too long to be worth keeping is cut to its length. A conversion of the file: the round-trip data of a DWG of
        /// R2000 stay data, as <see cref="ToDxf"/> gives them.
        /// </summary>
        internal static byte[] ToDxfBuffer(
            byte[] file,
            out int length,
            IList<string> supportFolders = null,
            ProgressSteps progress = null,
            CancellationToken stop = default
        ) =>
            ToDxfBuffer(
                file,
                out length,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                supportFolders,
                progress,
                stop,
                false
            );

        private static byte[] ToDxfBuffer(
            byte[] file,
            out int length,
            out DxfColor currentColor,
            out HashSet<ulong> skippedHandles,
            out List<DwgRawObject> rawObjects,
            out IReadOnlyDictionary<string, int> brokenObjects,
            out int isolines,
            out Dictionary<ulong, DwgMTextSize> textSizes,
            IList<string> supportFolders = null,
            ProgressSteps progress = null,
            CancellationToken stop = default,
            bool restore = true
        )
        {
            try
            {
                return DwgTranscoder.ToDxfBuffer(
                    file,
                    out length,
                    out currentColor,
                    out skippedHandles,
                    out rawObjects,
                    out brokenObjects,
                    out isolines,
                    out textSizes,
                    supportFolders,
                    progress,
                    stop,
                    restore
                );
            }
            catch (Exception fault)
                when (!(fault is FormatException)
                    && !(fault is NotSupportedException)
                    && !(fault is OutOfMemoryException)
                    && !(fault is OperationCanceledException)
                )
            {
                throw new FormatException("The DWG file is broken: " + fault.Message, fault);
            }
        }

        /// <summary>
        /// The DXF that says what the DWG in <paramref name="file"/> says, as the bytes of a text DXF file in the drawing's
        /// code page; the files of shapes are looked for in <paramref name="supportFolders"/>.
        /// </summary>
        internal static byte[] ToDxf(
            byte[] file,
            IList<string> supportFolders = null,
            ProgressSteps progress = null,
            CancellationToken stop = default
        ) => ToDxfWithColor(file, out _, supportFolders, progress, stop);

        private static byte[] ToDxfWithColor(
            byte[] file,
            out DxfColor currentColor,
            IList<string> supportFolders = null,
            ProgressSteps progress = null,
            CancellationToken stop = default
        )
        {
            try
            {
                return DwgTranscoder.ToDxf(file, out currentColor, supportFolders, progress, stop);
            }
            catch (Exception fault)
                when (!(fault is FormatException)
                    && !(fault is NotSupportedException)
                    && !(fault is OutOfMemoryException)
                    && !(fault is OperationCanceledException)
                )
            {
                // The decoders check what they read, and this is the net under them: whatever broken data still leads
                // them astray is reported as what it is, a broken file.
                throw new FormatException("The DWG file is broken: " + fault.Message, fault);
            }
        }

        private static DxfDocument Read(byte[] file, DxfReadOptions options)
        {
            byte[] bytes = ToDxfBuffer(
                file,
                out int length,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                options?.SupportFolders
            );

            using (var dxf = new MemoryStream(bytes, 0, length, false))
            {
                return DxfReader.Read(dxf, options);
            }
        }

        private static DxfDatabase Open(byte[] file, DxfReadOptions options)
        {
            byte[] dxf = ToDxfBuffer(
                file,
                out int length,
                out DxfColor currentColor,
                out HashSet<ulong> skippedHandles,
                out List<DwgRawObject> rawObjects,
                out IReadOnlyDictionary<string, int> brokenObjects,
                out int isolines,
                out Dictionary<ulong, DwgMTextSize> textSizes,
                options?.SupportFolders
            );
            DxfDatabase database = DxfDatabase.OpenDwg(dxf, length, CancellationToken.None);
            database.File.CurrentTrueColor = currentColor;
            database.File.SetSkippedHandles(skippedHandles);
            database.File.RawObjects = rawObjects;
            database.File.BrokenObjects = brokenObjects;
            database.File.DwgIsolines = isolines;
            database.File.MTextSizes = textSizes;
            DwgMTextSize.Keep(database, textSizes);
            database.File.FromDwg = true;
            return database;
        }

        private static byte[] BytesOf(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }
    }
}
