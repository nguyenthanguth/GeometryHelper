using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// Writes the DWG file of a DXF drawing: the header variables, the classes, the objects with their map, the small
    /// sections a file of R2004 and later carries, and the container around them. The records of the DXF are encoded by
    /// <see cref="DwgObjectWriter"/>; a record of a type it does not write yet is left out, every handle to it written as
    /// 0, and counted by type.
    /// </summary>
    internal sealed class DwgFileWriter
    {
        /// <summary>The versions written: AC1015 (R2000), AC1018 (R2004), AC1021 (R2007), AC1024 (R2010), AC1027 (R2013) and AC1032 (R2018).</summary>
        public static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        /// <summary>
        /// The library version written into the <c>AcDb:AppInfo</c> section of the file the calling thread writes; null
        /// (the default) writes the version of this assembly. A test that pins the bytes of a file sets it so a version
        /// bump does not change them.
        /// </summary>
        [ThreadStatic]
        internal static string AppVersionOverride;

        private static readonly byte[] HeaderStart =
        {
            0xCF,
            0x7B,
            0x1F,
            0x23,
            0xFD,
            0xDE,
            0x38,
            0xA9,
            0x5F,
            0x7C,
            0x68,
            0xB8,
            0x4E,
            0x6D,
            0x33,
            0x5F,
        };
        private static readonly byte[] HeaderEnd =
        {
            0x30,
            0x84,
            0xE0,
            0xDC,
            0x02,
            0x21,
            0xC7,
            0x56,
            0xA0,
            0x83,
            0x97,
            0x47,
            0xB1,
            0x92,
            0xCC,
            0xA0,
        };
        private static readonly byte[] ClassesStart =
        {
            0x8D,
            0xA1,
            0xC4,
            0xB8,
            0xC4,
            0xA9,
            0xF8,
            0xC5,
            0xC0,
            0xDC,
            0xF4,
            0x5F,
            0xE7,
            0xCF,
            0xB6,
            0x8A,
        };
        private static readonly byte[] ClassesEnd =
        {
            0x72,
            0x5E,
            0x3B,
            0x47,
            0x3B,
            0x56,
            0x07,
            0x3A,
            0x3F,
            0x23,
            0x0B,
            0xA0,
            0x18,
            0x30,
            0x49,
            0x75,
        };

        /// <summary>
        /// The values the specification does not name, as AutoCAD 2021 writes them in every drawing of R2018: by the name
        /// <see cref="DwgHeaderVariables"/> gives them.
        /// </summary>
        private static readonly Dictionary<string, object> Unnamed = new Dictionary<string, object>(
            StringComparer.Ordinal
        )
        {
            { "?1", 412148564080.0 },
            { "?2", 1.0 },
            { "?3", 1.0 },
            { "?4", 1.0 },
            { "?5", "m" },
            { "?6", string.Empty },
            { "?7", string.Empty },
            { "?8", string.Empty },
            { "?9", 0 },
            { "?10", 0 },
            { "?11", 0 },
            { "?12", 808464432 },
            { "?13", 486539264 },
            { "?14", 1295003696 },
            { "?15", 1295003696 },
            { "?16", 486539264 },
            { "?17", 808464432 },
            { "?22", 0UL },
            { "?23", 0 },
            { "?24", 10 },
            { "?25", 1.0 },
        };

        /// <summary>
        /// The values AutoCAD 2021 gives the header variables of a new drawing, in the units of a DWG (angles in radians),
        /// for those a DXF leaves out: <c>ISOLINES</c>, <c>TEXTQLTY</c>, <c>FACETRES</c>, <c>TSTACKALIGN</c> and
        /// <c>TSTACKSIZE</c> are in no DXF, and the writer's own drawings give few variables.
        /// </summary>
        private const string Defaults =
            "DIMASO=1;DIMSHO=1;REGENMODE=1;FILLMODE=1;PSLTSCALE=1;USRTIMER=1;WORLDVIEW=1;TILEMODE=1;VISRETAIN=1;PROXYGRAPHICS=1;"
            + "TREEDEPTH=3020;LUNITS=2;LUPREC=4;ATTMODE=1;SPLINESEGS=8;SURFU=6;SURFV=6;SURFTYPE=6;SURFTAB1=6;SURFTAB2=6;"
            + "SPLINETYPE=6;SHADEDGE=3;SHADEDIF=70;MAXACTVP=64;ISOLINES=8;TEXTQLTY=50;LTSCALE=1;TEXTSIZE=0.2;TRACEWID=0.05;"
            + "SKETCHINC=0.1;FACETRES=0.5;CMLSCALE=1;CELTSCALE=1;CECOLOR=256;DIMSCALE=1;DIMASZ=0.18;DIMEXO=0.0625;DIMDLI=0.38;"
            + "DIMEXE=0.18;DIMFXL=1;DIMALTMZF=100;DIMMZF=100;DIMJOGANG=0.78539816339744828;DIMTIH=1;DIMTOH=1;DIMTXT=0.18;DIMCEN=0.09;DIMALTF=25.4;"
            + "DIMLFAC=1;DIMTFAC=1;DIMGAP=0.09;DIMALTD=2;DIMDEC=4;DIMTDEC=4;DIMALTU=2;DIMALTTD=2;DIMLUNIT=2;DIMDSEP=46;"
            + "DIMTOLJ=1;DIMATFIT=3;DIMLWD=-2;DIMLWE=-2;TSTACKALIGN=1;TSTACKSIZE=70;SORTENTS=127;HIDETEXT=1;XCLIPFRAME=2;"
            + "DIMASSOC=2;OBSCOLOR=257;INTERSECTIONCOLOR=257;STEPSPERSEC=2;STEPSIZE=6;3DDWFPREC=2;LENSLENGTH=50;SHOWHIST=1;"
            + "PSOLWIDTH=0.25;PSOLHEIGHT=4;LOFTANG1=1.5707963267948966;LOFTANG2=1.5707963267948966;LOFTPARAM=7;LOFTNORMALS=1;"
            + "LATITUDE=37.795;LONGITUDE=-122.394;TIMEZONE=-8000;LIGHTGLYPHDISPLAY=1;TILEMODELIGHTSYNCH=1;DWFFRAME=2;"
            + "REALWORLDSCALE=1;INTERFERECOLOR=1";

        /// <summary>
        /// The classes of the objects of the draw order, of fields and of data links, as AutoCAD lists them: DXF name, C++ name
        /// and proxy flags.
        /// </summary>
        private static readonly string[][] ClassesOfFields =
        {
            new[] { "SORTENTSTABLE", "AcDbSortentsTable", "0" },
            new[] { "FIELD", "AcDbField", "1152" },
            new[] { "FIELDLIST", "AcDbFieldList", "1152" },
            new[] { "DATALINK", "AcDbDataLink", "1152" },
        };

        private static readonly string[] RequiredTables =
        {
            "VPORT",
            "LTYPE",
            "LAYER",
            "STYLE",
            "VIEW",
            "UCS",
            "APPID",
            "DIMSTYLE",
            "BLOCK_RECORD",
        };

        private static readonly Dictionary<string, string> DefaultValues = ParseDefaults();

        private readonly DwgDrawing _drawing;
        private readonly string _version;
        private readonly int _number;
        private readonly List<string> _classNames = new List<string>();
        private readonly HashSet<string> _classNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<ulong> _written = new HashSet<ulong>();
        private readonly SortedDictionary<string, int> _left = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _classCounts = new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase
        );
        private DwgObjectWriter _objects;
        private ulong _handseed;
        private ulong _viewportHeaders;
        private int _maintenance;

        private DwgFileWriter(DwgDrawing drawing, string version)
        {
            _drawing = drawing;
            _version = version;
            _number = DwgContainer.NumberOf(version);
        }

        /// <summary>The types left out because they are not written yet, with the count of each, by name.</summary>
        public IDictionary<string, int> LeftOut => _left;

        /// <summary>The number of objects written.</summary>
        public int Written => _written.Count;

        /// <summary>The bytes of the DWG file of <paramref name="drawing"/> in <paramref name="version"/>.</summary>
        public static byte[] Write(DwgDrawing drawing, string version, out DwgFileWriter writer) =>
            Write(drawing, version, out writer, null);

        /// <summary>
        /// The bytes of the DWG file of <paramref name="drawing"/>, as <see cref="Write(DwgDrawing, string, out DwgFileWriter)"/>,
        /// how far it has got told to <paramref name="progress"/> (null for none): the objects written to 0.95 of the whole,
        /// the file put together to 1.
        /// </summary>
        public static byte[] Write(DwgDrawing drawing, string version, out DwgFileWriter writer, ProgressSteps progress)
        {
            writer = new DwgFileWriter(drawing, version);
            drawing.BringKeptVariables(version);
            writer.RefuseHandlesWithoutRoom();
            writer.EnsureRequiredTables();
            writer.RegisterApplications();
            writer.RegisterLayers();
            return writer.WriteBody(progress);
        }

        // The applications the extended data of the drawing names and the APPID table lacks get a record, as AutoCAD's AUDIT
        // gives them one: the data of an application with none cannot be written.
        private void RegisterApplications()
        {
            DwgRecord table = _drawing.Table("APPID");

            if (table == null)
            {
                return;
            }

            List<string> lacking = null;

            foreach (DwgRecord record in _drawing.All)
            {
                foreach (KeyValuePair<int, string> group in record.XData)
                {
                    if (group.Key != 1001)
                    {
                        continue;
                    }

                    // A no-break space at an end is part of the name, as AutoCAD keeps it.
                    string name = group.Value.Trim(' ', '\t', '\r', '\n');

                    if (
                        name.Length > 0
                        && _drawing.HandleOf("APPID", name) == 0
                        && !(lacking?.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? false)
                    )
                    {
                        (lacking ?? (lacking = new List<string>())).Add(name);
                    }
                }
            }

            if (lacking == null)
            {
                return;
            }

            PastEveryHandle();

            foreach (string name in lacking)
            {
                var application = new DwgRecord
                {
                    Type = "APPID",
                    Handle = ++_handseed,
                    Owner = table.Handle,
                };
                application.Body.Add(new KeyValuePair<int, string>(100, "AcDbSymbolTableRecord"));
                application.Body.Add(new KeyValuePair<int, string>(100, "AcDbRegAppTableRecord"));
                application.Body.Add(new KeyValuePair<int, string>(2, name));
                application.Body.Add(new KeyValuePair<int, string>(70, "0"));
                table.Records.Add(application);
                _drawing.RegisterRecord(application);
                _drawing.RegisterName("APPID", name, application.Handle);
            }
        }

        // A layer an entity names and the LAYER table lacks gets a record, as AutoCAD 2021 makes it reading a DXF (colour 7,
        // Continuous, the plot style of layer 0): with none the entity would be written with no layer.
        private void RegisterLayers()
        {
            DwgRecord table = _drawing.Table("LAYER");

            if (table == null)
            {
                return;
            }

            // In the order the entities are met.
            var lacking = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DwgRecord entity in EachEntityRecord())
            {
                string name = ReferencedLayerOf(entity);

                if (name.Length > 0 && _drawing.HandleOf("LAYER", name) == 0 && seen.Add(name))
                {
                    lacking.Add(name);
                }
            }

            if (lacking.Count == 0)
            {
                return;
            }

            PastEveryHandle();
            DwgRecord zero = _drawing.Find(_drawing.HandleOf("LAYER", "0"));
            string plotStyle = zero?.Body.Find(g => g.Key == 390).Value;

            foreach (string name in lacking)
            {
                var layer = new DwgRecord
                {
                    Type = "LAYER",
                    Handle = ++_handseed,
                    Owner = table.Handle,
                };
                layer.Body.Add(new KeyValuePair<int, string>(100, "AcDbSymbolTableRecord"));
                layer.Body.Add(new KeyValuePair<int, string>(100, "AcDbLayerTableRecord"));
                layer.Body.Add(new KeyValuePair<int, string>(2, name));
                layer.Body.Add(new KeyValuePair<int, string>(70, "0"));
                layer.Body.Add(new KeyValuePair<int, string>(62, "7"));
                layer.Body.Add(new KeyValuePair<int, string>(6, "Continuous"));

                if (plotStyle != null)
                {
                    layer.Body.Add(new KeyValuePair<int, string>(390, plotStyle));
                }

                table.Records.Add(layer);
                _drawing.RegisterRecord(layer);
                _drawing.RegisterName("LAYER", name, layer.Handle);
            }
        }

        /// <summary>Writes <paramref name="drawing"/> without synthesising missing tables, for testing byte-equality when synthesis does not trigger.</summary>
        internal static byte[] WriteWithoutSynthesis(DwgDrawing drawing, string version) =>
            new DwgFileWriter(drawing, version).WriteBody(null);

        /// <summary>
        /// Lists the classes of <see cref="ClassesOfFields"/> that the drawing holds objects of and its CLASSES section does not
        /// list, as a drawing made in code does: a DWG names the type of each object by its class.
        /// </summary>
        private void ListClassesOfFields()
        {
            foreach (string[] one in ClassesOfFields)
            {
                if (
                    _drawing.Classes.Exists(c =>
                        string.Equals(c.Of(null).Text(1).Trim(), one[0], StringComparison.OrdinalIgnoreCase)
                    ) || !_drawing.Objects.Exists(r => r.Type == one[0])
                )
                {
                    continue;
                }

                var record = new DwgRecord { Type = "CLASS" };
                record.Groups.Add(new KeyValuePair<int, string>(1, one[0]));
                record.Groups.Add(new KeyValuePair<int, string>(2, one[1]));
                record.Groups.Add(new KeyValuePair<int, string>(3, "ObjectDBX Classes"));
                record.Groups.Add(new KeyValuePair<int, string>(90, one[2]));
                record.Groups.Add(new KeyValuePair<int, string>(280, "0"));
                record.Groups.Add(new KeyValuePair<int, string>(281, "0"));
                record.Split();
                _drawing.Classes.Add(record);
            }
        }

        // The greatest handle a file of R12 or a file recovered may bring: four thousand million are left above it. Past the
        // last handle of all the count would come round to nought, and the file could not be read again.
        internal const ulong LastHandle = 0xFFFFFFFF00000000;

        // The greatest handle written: what a conversion or a session gave past LastHandle still has its room.
        private const ulong LastHandleWritten = LastHandle + 0x80000000;

        private void RefuseHandlesWithoutRoom()
        {
            foreach (DwgRecord record in _drawing.All)
            {
                if (record.Handle > LastHandleWritten)
                {
                    throw new NotSupportedException(
                        "The drawing holds the handle "
                            + record.Handle.ToString("X", CultureInfo.InvariantCulture)
                            + ", which leaves no room for the handles a DWG needs."
                    );
                }
            }
        }

        // $HANDSEED as the header gives it; nought where it leaves no room, as no drawing has given out that many handles.
        private ulong HeaderSeed()
        {
            ulong seed = DwgRecord.Hex(_drawing.HeaderText("HANDSEED", "0"));
            return seed > LastHandleWritten ? 0 : seed;
        }

        /// <summary>
        /// Moves the next handle past every handle the drawing names, left out ones too, for a dictionary entry that names a
        /// record left out must not find an object of ours under its handle.
        /// </summary>
        private void PastEveryHandle()
        {
            ulong seed = HeaderSeed();
            _handseed = Math.Max(_handseed, seed > 0 ? seed - 1 : 0);

            foreach (DwgRecord record in _drawing.All)
            {
                _handseed = Math.Max(_handseed, record.Handle);
            }
        }

        /// <summary>
        /// The classes AutoCAD requires in CLASSES when a drawing holds records of their type and DXF omits them (as for
        /// drawings built in code, or a DXF with no CLASSES section at all, whose tables, pictures and wipeouts would be left
        /// out of the DWG with no class to give them a type): DXF name, C++ name, application name, proxy flags, entity flag
        /// ("1" or "0"), and minimum DWG version number (0 for all versions).
        /// </summary>
        private static readonly string[][] ClassesOfExtensions =
        {
            new[] { "SURFACE", "AcDbSurface", "ObjectDBX Classes", "4095", "1", "0" },
            new[] { "PLANESURFACE", "AcDbPlaneSurface", "ObjectDBX Classes", "4095", "1", "0" },
            new[] { "NURBSURFACE", "AcDbNurbSurface", "ObjectDBX Classes", "0", "1", "0" },
            new[] { "EXTRUDEDSURFACE", "AcDbExtrudedSurface", "ObjectDBX Classes", "0", "1", "0" },
            new[] { "REVOLVEDSURFACE", "AcDbRevolvedSurface", "ObjectDBX Classes", "0", "1", "0" },
            new[] { "LOFTEDSURFACE", "AcDbLoftedSurface", "ObjectDBX Classes", "0", "1", "0" },
            new[] { "SWEPTSURFACE", "AcDbSweptSurface", "ObjectDBX Classes", "0", "1", "0" },
            new[] { "HELIX", "AcDbHelix", "ObjectDBX Classes", "4095", "1", "0" },
            new[] { "MULTILEADER", "AcDbMLeader", "ACDB_MLEADER_CLASS", "1025", "1", "0" },
            new[] { "ARC_DIMENSION", "AcDbArcDimension", "ObjectDBX Classes", "1025", "1", "0" },
            new[] { "LARGE_RADIAL_DIMENSION", "AcDbRadialDimensionLarge", "ObjectDBX Classes", "1025", "1", "0" },
            new[]
            {
                "DIMASSOC",
                "AcDbDimAssoc",
                "\"AcDbDimAssoc|Product Desc:     AcDim ARX App For Dimension|Company:          Autodesk, Inc.|WEB Address:      www.autodesk.com\"",
                "0",
                "0",
                "0",
            },
            new[] { "BREAKDATA", "AcDbBreakData", "ObjectDBX Classes", "1024", "0", "0" },
            new[]
            {
                "ACDB_TEXTOBJECTCONTEXTDATA_CLASS",
                "AcDbTextObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_MTEXTOBJECTCONTEXTDATA_CLASS",
                "AcDbMTextObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS",
                "AcDbMTextAttributeObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_BLKREFOBJECTCONTEXTDATA_CLASS",
                "AcDbBlkRefObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_HATCHSCALECONTEXTDATA_CLASS",
                "AcDbHatchScaleContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_HATCHVIEWCONTEXTDATA_CLASS",
                "AcDbHatchViewContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_MLEADEROBJECTCONTEXTDATA_CLASS",
                "AcDbMLeaderObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_LEADEROBJECTCONTEXTDATA_CLASS",
                "AcDbLeaderObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_FCFOBJECTCONTEXTDATA_CLASS",
                "AcDbFcfObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbAlignedDimensionObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_RADIMOBJECTCONTEXTDATA_CLASS",
                "AcDbRadialDimensionObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbDiametricDimensionObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbAngularDimensionObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbOrdinateDimensionObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[]
            {
                "ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS",
                "AcDbRadialDimensionLargeObjectContextData",
                "ObjectDBX Classes",
                "1153",
                "0",
                "0",
            },
            new[] { "ACDBASSOCNETWORK", "AcDbAssocNetwork", "ObjectDBX Classes", "1025", "0", "0" },
            new[] { "ACDBASSOCACTION", "AcDbAssocAction", "ObjectDBX Classes", "1025", "0", "0" },
            new[] { "ACDBASSOCDEPENDENCY", "AcDbAssocDependency", "ObjectDBX Classes", "1025", "0", "0" },
            new[] { "ACDBASSOCARRAYACTIONBODY", "AcDbAssocArrayActionBody", "ObjectDBX Classes", "1025", "0", "0" },
            new[]
            {
                "ACDBASSOCARRAYMODIFYACTIONBODY",
                "AcDbAssocArrayModifyActionBody",
                "ObjectDBX Classes",
                "1025",
                "0",
                "0",
            },
            new[] { "ACDBASSOCVERTEXACTIONPARAM", "AcDbAssocVertexActionParam", "ObjectDBX Classes", "1025", "0", "0" },
            new[] { "ACDBASSOCEDGEACTIONPARAM", "AcDbAssocEdgeActionParam", "ObjectDBX Classes", "1025", "0", "0" },
            new[] { "AcDbCenterMarkActionBody", "AcDbCenterMarkActionBody", "AcDbSmartCenter", "1153", "0", "0" },
            new[] { "AcDbCenterLineActionBody", "AcDbCenterLineActionBody", "AcDbSmartCenter", "1153", "0", "0" },
            new[] { "VISUALSTYLE", "AcDbVisualStyle", "ObjectDBX Classes", "4095", "0", "0" },
            new[] { "ACAD_TABLE", "AcDbTable", "ObjectDBX Classes", "1025", "1", "0" },
            new[] { "TABLESTYLE", "AcDbTableStyle", "ObjectDBX Classes", "4095", "0", "0" },
            new[] { "MLEADERSTYLE", "AcDbMLeaderStyle", "ACDB_MLEADERSTYLE_CLASS", "4095", "0", "0" },
            new[] { "IMAGE", "AcDbRasterImage", "ISM", "2175", "1", "0" },
            new[] { "IMAGEDEF", "AcDbRasterImageDef", "ISM", "0", "0", "0" },
            new[] { "IMAGEDEF_REACTOR", "AcDbRasterImageDefReactor", "ISM", "1", "0", "0" },
            new[] { "RASTERVARIABLES", "AcDbRasterVariables", "ISM", "0", "0", "0" },
            new[]
            {
                "WIPEOUT",
                "AcDbWipeout",
                "WipeOut|Product Desc: Object Enabler for WipeOut entity | Company: Autodesk, Inc. | WEB Address: www.autodesk.com",
                "2175",
                "1",
                "0",
            },
            new[]
            {
                "WIPEOUTVARIABLES",
                "AcDbWipeoutVariables",
                "\"WipeOut|Product Desc:     WipeOut Dbx Application|Company:          Autodesk, Inc.|WEB Address:      www.autodesk.com\"",
                "0",
                "0",
                "0",
            },
            new[] { "PDFUNDERLAY", "AcDbPdfReference", "ObjectDBX Classes", "4095", "1", "0" },
            new[] { "PDFDEFINITION", "AcDbPdfDefinition", "ObjectDBX Classes", "1153", "0", "0" },
            new[] { "DWFUNDERLAY", "AcDbDwfReference", "ObjectDBX Classes", "1153", "1", "0" },
            new[] { "DWFDEFINITION", "AcDbDwfDefinition", "ObjectDBX Classes", "1153", "0", "0" },
            new[] { "DGNUNDERLAY", "AcDbDgnReference", "ObjectDBX Classes", "1153", "1", "0" },
            new[] { "DGNDEFINITION", "AcDbDgnDefinition", "ObjectDBX Classes", "1153", "0", "0" },
            new[] { "SPATIAL_FILTER", "AcDbSpatialFilter", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "LAYER_FILTER", "AcDbLayerFilter", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "MATERIAL", "AcDbMaterial", "ObjectDBX Classes", "1153", "0", "0" },
            new[] { "DBCOLOR", "AcDbColor", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "SCALE", "AcDbScale", "ObjectDBX Classes", "1153", "0", "0" },
            new[] { "PLOTSETTINGS", "AcDbPlotSettings", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "ACDBDICTIONARYWDFLT", "AcDbDictionaryWithDefault", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "DICTIONARYVAR", "AcDbDictionaryVar", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "DATATABLE", "AcDbDataTable", "ObjectDBX Classes", "0", "0", "0" },
            new[] { "ACDBDATATABLE", "AcDbDataTable", "ObjectDBX Classes", "0", "0", "0" },
        };

        /// <summary>
        /// Lists the classes of <see cref="ClassesOfExtensions"/> that the drawing holds records of and its CLASSES section
        /// does not list, as for drawings made in code: a record of a type with no class is left out of DWG.
        /// </summary>
        private void ListClassesOfExtensions()
        {
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DwgRecord one in _drawing.Classes)
            {
                listed.Add(one.Of(null).Text(1).Trim());
            }

            HashSet<string> neededObjects = null;
            HashSet<string> neededEntities = null;

            foreach (string[] one in ClassesOfExtensions)
            {
                int minVersion = DwgRecord.Int(one[5]);

                if ((minVersion > 0 && _number < minVersion) || listed.Contains(one[0]))
                {
                    continue;
                }

                if (one[4] == "1")
                {
                    (neededEntities ?? (neededEntities = new HashSet<string>(StringComparer.Ordinal))).Add(one[0]);
                }
                else
                {
                    (neededObjects ?? (neededObjects = new HashSet<string>(StringComparer.Ordinal))).Add(one[0]);
                }
            }

            HashSet<string> present = null;

            if (neededObjects != null)
            {
                foreach (DwgRecord r in _drawing.Objects)
                {
                    if (neededObjects.Contains(r.Type))
                    {
                        (present ?? (present = new HashSet<string>(StringComparer.Ordinal))).Add(r.Type);

                        if (present.Count == neededObjects.Count)
                        {
                            break;
                        }
                    }
                }
            }

            if (neededEntities != null)
            {
                int foundEntities = 0;

                foreach (DwgRecord r in _drawing.All)
                {
                    if (neededEntities.Contains(r.Type))
                    {
                        if ((present ?? (present = new HashSet<string>(StringComparer.Ordinal))).Add(r.Type))
                        {
                            if (++foundEntities == neededEntities.Count)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            if (present == null)
            {
                return;
            }

            foreach (string[] one in ClassesOfExtensions)
            {
                if (!present.Contains(one[0]))
                {
                    continue;
                }

                var record = new DwgRecord { Type = "CLASS" };
                record.Groups.Add(new KeyValuePair<int, string>(1, one[0]));
                record.Groups.Add(new KeyValuePair<int, string>(2, one[1]));
                record.Groups.Add(new KeyValuePair<int, string>(3, one[2]));
                record.Groups.Add(new KeyValuePair<int, string>(90, one[3]));
                record.Groups.Add(new KeyValuePair<int, string>(280, "0"));
                record.Groups.Add(new KeyValuePair<int, string>(281, one[4]));
                record.Split();
                _drawing.Classes.Add(record);
            }
        }

        /// <summary>
        /// Lists the class CELLSTYLEMAP where a file before R2010 is given a map for a table style (<see cref="AddCellStyleMaps"/>)
        /// and its CLASSES section does not list it.
        /// </summary>
        private void ListClassOfCellStyleMaps()
        {
            if (
                _number >= 1024
                || _drawing.Classes.Exists(c =>
                    string.Equals(c.Of(null).Text(1).Trim(), "CELLSTYLEMAP", StringComparison.OrdinalIgnoreCase)
                )
                || !_drawing.Objects.Exists(r => r.Type == "TABLESTYLE" && NeedsCellStyleMap(r))
            )
            {
                return;
            }

            var record = new DwgRecord { Type = "CLASS" };
            record.Groups.Add(new KeyValuePair<int, string>(1, "CELLSTYLEMAP"));
            record.Groups.Add(new KeyValuePair<int, string>(2, "AcDbCellStyleMap"));
            record.Groups.Add(new KeyValuePair<int, string>(3, "ObjectDBX Classes"));
            record.Groups.Add(new KeyValuePair<int, string>(90, "1152"));
            record.Groups.Add(new KeyValuePair<int, string>(280, "0"));
            record.Groups.Add(new KeyValuePair<int, string>(281, "0"));
            record.Split();
            _drawing.Classes.Add(record);
        }

        /// <summary>
        /// From R2004 an entity names a colour of a book by the handle of its DBCOLOR, which a drawing made from a DXF with
        /// none of them, or in code, does not hold: its name was lost. One is made here for each name an entity gives and no
        /// DBCOLOR holds, with the colour of the first entity of the name, in the dictionary ACAD_COLOR, made where there is none.
        /// </summary>
        private void AddBookColours()
        {
            if (_number < 1018)
            {
                return;
            }

            var held = new HashSet<string>(StringComparer.Ordinal);
            var lacking = new List<(string Name, int Index, int Rgb)>();

            foreach (DwgRecord record in _drawing.Objects)
            {
                if (record.Type == "DBCOLOR" && record.Of("AcDbColor").Has(430))
                {
                    held.Add(record.Of("AcDbColor").Text(430).Trim());
                }
            }

            foreach (DwgRecord record in _drawing.All)
            {
                if (!record.Body.Exists(g => g.Key == 430))
                {
                    continue;
                }

                DwgGroups entity = record.Of("AcDbEntity");

                if (entity.Has(430) && entity.Has(420))
                {
                    string name = entity.Text(430).Trim();

                    if (name.IndexOf('$') > 0 && held.Add(name))
                    {
                        lacking.Add((name, entity.Int(62, 256), entity.Int(420)));
                    }
                }
            }

            DwgRecord root = lacking.Count == 0 ? null : Root();

            if (root == null)
            {
                return;
            }

            PastEveryHandle();
            string Hex(ulong handle) => handle.ToString("X", CultureInfo.InvariantCulture);
            DwgRecord colours = _drawing.Find(EntryOf(root, "ACAD_COLOR"));

            DwgRecord Made(string type, ulong handle, params (int Code, string Value)[] groups)
            {
                var record = new DwgRecord { Type = type };
                record.Groups.Add(new KeyValuePair<int, string>(5, Hex(handle)));

                foreach ((int code, string value) in groups)
                {
                    record.Groups.Add(new KeyValuePair<int, string>(code, value));
                }

                record.Split();
                _drawing.RegisterRecord(record);
                _drawing.Objects.Add(record);
                return record;
            }

            if (colours == null)
            {
                colours = Made("DICTIONARY", ++_handseed, (330, Hex(root.Handle)), (100, "AcDbDictionary"), (281, "1"));
                root.Body = new List<KeyValuePair<int, string>>(root.Body)
                {
                    new KeyValuePair<int, string>(3, "ACAD_COLOR"),
                    new KeyValuePair<int, string>(350, Hex(colours.Handle)),
                };
            }

            var entries = new List<KeyValuePair<int, string>>(colours.Body);

            foreach ((string name, int index, int rgb) in lacking)
            {
                DwgRecord colour = Made(
                    "DBCOLOR",
                    ++_handseed,
                    (102, "{ACAD_REACTORS"),
                    (330, Hex(colours.Handle)),
                    (102, "}"),
                    (330, Hex(colours.Handle)),
                    (100, "AcDbColor"),
                    (62, index.ToString(CultureInfo.InvariantCulture)),
                    (420, rgb.ToString(CultureInfo.InvariantCulture)),
                    (430, name)
                );
                entries.Add(new KeyValuePair<int, string>(3, name));
                entries.Add(new KeyValuePair<int, string>(350, Hex(colour.Handle)));
            }

            colours.Body = entries;
        }

        /// <summary>
        /// A table style of a file before R2010 keeps its cell styles in a CELLSTYLEMAP under its extension dictionary, in
        /// the entry <c>ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP</c>, which AutoCAD makes for each style it saves so and
        /// the DXF of a drawing of R2010 or later does not hold. The map is made here, with the next handle, for each style
        /// that has none, in its extension dictionary or in one made for it; the map's cell styles are the style's three rows.
        /// </summary>
        private void AddCellStyleMaps(List<DwgRecord> records)
        {
            foreach (
                DwgRecord style in records.FindAll(record => record.Type == "TABLESTYLE" && NeedsCellStyleMap(record))
            )
            {
                PastEveryHandle();
                DwgRecord dictionary = style.XDictionary == 0 ? null : _drawing.Find(style.XDictionary);
                string mapHandle;

                if (dictionary != null && dictionary.Type == "DICTIONARY" && _written.Contains(dictionary.Handle))
                {
                    mapHandle = (++_handseed).ToString("X", CultureInfo.InvariantCulture);
                    dictionary.Body = new List<KeyValuePair<int, string>>(dictionary.Body)
                    {
                        new KeyValuePair<int, string>(3, CellStyleMapEntry),
                        new KeyValuePair<int, string>(360, mapHandle),
                    };
                }
                else
                {
                    string dictionaryHandle = (++_handseed).ToString("X", CultureInfo.InvariantCulture);
                    mapHandle = (++_handseed).ToString("X", CultureInfo.InvariantCulture);
                    dictionary = new DwgRecord { Type = "DICTIONARY" };
                    dictionary.Groups.AddRange(
                        new[]
                        {
                            new KeyValuePair<int, string>(5, dictionaryHandle),
                            new KeyValuePair<int, string>(
                                330,
                                style.Handle.ToString("X", CultureInfo.InvariantCulture)
                            ),
                            new KeyValuePair<int, string>(100, "AcDbDictionary"),
                            new KeyValuePair<int, string>(280, "1"),
                            new KeyValuePair<int, string>(281, "1"),
                            new KeyValuePair<int, string>(3, CellStyleMapEntry),
                            new KeyValuePair<int, string>(360, mapHandle),
                        }
                    );
                    dictionary.Split();
                    style.XDictionary = dictionary.Handle;
                    _written.Add(dictionary.Handle);
                    records.Add(dictionary);
                }

                string owner = dictionary.Handle.ToString("X", CultureInfo.InvariantCulture);
                var map = new DwgRecord { Type = "CELLSTYLEMAP" };
                map.Groups.AddRange(
                    new[]
                    {
                        new KeyValuePair<int, string>(5, mapHandle),
                        new KeyValuePair<int, string>(102, "{ACAD_REACTORS"),
                        new KeyValuePair<int, string>(330, owner),
                        new KeyValuePair<int, string>(102, "}"),
                        new KeyValuePair<int, string>(330, owner),
                        new KeyValuePair<int, string>(100, "AcDbCellStyleMap"),
                    }
                );
                map.Split();
                _objects.CellStyleMapStyles[map.Handle] = style;
                _written.Add(map.Handle);
                records.Add(map);
            }
        }

        private const string CellStyleMapEntry = "ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP";

        /// <summary>
        /// Whether a table style of a file before R2010 has no CELLSTYLEMAP to its name: it has no extension dictionary, or one
        /// that holds no entry <c>ACAD_ROUNDTRIP_2008_TABLESTYLE_CELLSTYLEMAP</c> (AutoCAD gives a style of R2010 or later an
        /// empty one where it has no map to keep).
        /// </summary>
        private bool NeedsCellStyleMap(DwgRecord style)
        {
            DwgRecord held = style.XDictionary == 0 ? null : _drawing.Find(style.XDictionary);
            return held == null
                || held.Type != "DICTIONARY"
                || !held.Of("AcDbDictionary").Each(3).Exists(name => name.Trim() == CellStyleMapEntry);
        }

        /// <summary>
        /// A file of R2000 holds a table of viewport entity headers (an object of its own, named in the header variables as
        /// the viewport entities, empty where no viewport is numbered) and a header for each viewport AutoCAD has numbered
        /// (group 69 over 0), which the viewport points to; AutoCAD lists one that names no viewport first. They are made
        /// here: the table takes the handle B where the drawing has none, as AutoCAD gives it, and the headers the next
        /// handles past every one the drawing names, in the order of the viewports' numbers.
        /// </summary>
        private void AddViewportHeaders(List<DwgRecord> records)
        {
            List<DwgRecord> viewports = records.FindAll(record =>
                record.Type == "VIEWPORT" && record.Of("AcDbViewport").Int(69) > 0
            );

            viewports.Sort(
                (a, b) =>
                {
                    int order = a.Of("AcDbViewport").Int(69).CompareTo(b.Of("AcDbViewport").Int(69));
                    return order != 0 ? order : a.Handle.CompareTo(b.Handle);
                }
            );
            PastEveryHandle();
            var table = new DwgRecord { Type = DwgObjectWriter.ViewportHeaderControl, Records = new List<DwgRecord>() };
            table.Handle = _drawing.Find(0xB) == null && !_written.Contains(0xB) ? 0xB : ++_handseed;
            _viewportHeaders = table.Handle;
            _written.Add(table.Handle);
            records.Add(table);

            for (int i = 0; viewports.Count > 0 && i <= viewports.Count; i++)
            {
                var header = new DwgRecord
                {
                    Type = DwgObjectWriter.ViewportHeader,
                    Handle = ++_handseed,
                    Owner = table.Handle,
                    Body = new List<KeyValuePair<int, string>>(),
                };

                if (i > 0)
                {
                    header.Body.Add(
                        new KeyValuePair<int, string>(
                            340,
                            viewports[i - 1].Handle.ToString("X", CultureInfo.InvariantCulture)
                        )
                    );
                    _objects.ViewportHeaders[viewports[i - 1].Handle] = header.Handle;
                }

                _written.Add(header.Handle);
                table.Records.Add(header);
                records.Add(header);
            }
        }

        // An object kept as it was read is written only under the owner it had: not where the owner is left out or gone, nor
        // where the dictionary that owned it no longer names it. Nor where its own data names an object that is not written
        // by a hard handle: AutoCAD refuses a file whose ACSH_HISTORY_CLASS names an evaluation graph that is not there.
        private void LeaveOutOrphans(List<DwgRecord> records)
        {
            var entries = new Dictionary<ulong, HashSet<ulong>>();
            bool left = true;

            while (left)
            {
                left = false;

                foreach (DwgRecord record in records)
                {
                    if (record.Raw != null && _written.Contains(record.Handle) && LacksWhatItHolds(record.Raw))
                    {
                        // A record of vlax-ldata-put that names what is gone is kept without it, as AutoCAD keeps it.
                        record.Raw = WithoutGone(record.Raw) ?? record.Raw;
                    }

                    if (
                        record.Raw != null
                        && _written.Contains(record.Handle)
                        && (IsOrphan(record, entries) || LacksWhatItHolds(record.Raw))
                    )
                    {
                        _written.Remove(record.Handle);
                        _left.TryGetValue(record.Type, out int count);
                        _left[record.Type] = count + 1;
                        left = true;
                    }
                }
            }

            records.RemoveAll(record => !_written.Contains(record.Handle));
        }

        // The record without what it names that is not written; null where it stays as it is or cannot be read.
        private DwgRawObject WithoutGone(DwgRawObject raw)
        {
            try
            {
                return raw.WithoutGone(_written.Contains);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // Whether a handle of hard ownership (code 3) or of a hard pointer (5) among the class's own names an object that is not
        // written. A handle given as a distance from the object's own does not say its kind and is not looked at.
        private bool LacksWhatItHolds(DwgRawObject raw)
        {
            var handles = new DwgBitReader(raw.Bytes, raw.HandlesAt, raw.HandlesAt + raw.HandleBits);

            while (handles.Remaining >= 8)
            {
                ulong target = handles.Handle(raw.Handle, out int code);

                if ((code == 3 || code == 5) && target != 0 && !_written.Contains(target))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsOrphan(DwgRecord record, Dictionary<ulong, HashSet<ulong>> entries)
        {
            if (record.Owner == 0 || !_written.Contains(record.Owner))
            {
                return true;
            }

            DwgRecord owner = _drawing.Find(record.Owner);

            // A solid moved or rebuilt names no history any more, and keeps none.
            if (owner != null && record.Type == "ACSH_HISTORY_CLASS" && !NamesHistory(owner, record.Handle))
            {
                return true;
            }

            if (owner == null || (owner.Type != "DICTIONARY" && owner.Type != "ACDBDICTIONARYWDFLT"))
            {
                return false;
            }

            // The entries of each dictionary are read once: one may hold 100 000 of the records of vlax-ldata-put.
            if (!entries.TryGetValue(owner.Handle, out HashSet<ulong> named))
            {
                named = new HashSet<ulong>();

                foreach (KeyValuePair<int, string> group in owner.Body)
                {
                    if (group.Key == 350 || group.Key == 360)
                    {
                        named.Add(DwgRecord.Hex(group.Value));
                    }
                }

                entries[owner.Handle] = named;
            }

            return !named.Contains(record.Handle);
        }

        private static bool NamesHistory(DwgRecord solid, ulong history) =>
            solid.Body.Exists(g => g.Key == 350 && DwgRecord.Hex(g.Value) == history);

        private bool IsWritten(ulong handle) => handle == 0 || _written.Contains(handle);

        /// <summary>Whether a DIMASSOC has a point whose objects are all written.</summary>
        private bool TiesWrittenObjects(DwgRecord record) =>
            DwgObjectWriter.TiedPoints(record.Of("AcDbDimAssoc"), _written, new List<List<KeyValuePair<int, string>>>())
            != 0;

        /// <summary>Whether the pointers of the groups of <paramref name="code"/> past the marker <paramref name="after"/> (none: all) are to written objects; the first only where <paramref name="first"/> is set.</summary>
        private bool PointersAreWritten(DwgRecord record, int code, string after, bool first = false)
        {
            bool past = after == null;

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key == 100)
                {
                    past |= group.Value.Trim() == after;
                }
                else if (past && group.Key == code)
                {
                    if (!IsWritten(DwgRecord.Hex(group.Value)))
                    {
                        return false;
                    }

                    if (first)
                    {
                        return true;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Whether the actions a network names are all written. A network of model or paper space lists only the others where
        /// one is a group of constraints, as a save as DXF of another version does: the writer lists what is written, and the
        /// other groups, the variables and the arrays of the drawing stay with it. One of a block definition is kept whole.
        /// </summary>
        private bool NetworkIsWhole(DwgRecord record)
        {
            bool past = false;
            bool layout = _drawing.IsOfALayout(record);

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key == 100)
                {
                    past |= group.Value.Trim() == "AcDbAssocNetwork";
                }
                else if (past && group.Key == 360)
                {
                    ulong action = DwgRecord.Hex(group.Value);

                    if (!IsWritten(action) && !(layout && _drawing.Find(action)?.Type == "ACDBASSOC2DCONSTRAINTGROUP"))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Whether the graph, network, parameter or network object <paramref name="record"/> has to be left out for what it needs and lacks.</summary>
        private bool IsLeftOut(DwgRecord record)
        {
            switch (record.Type)
            {
                case "ACAD_EVALUATION_GRAPH":
                    // A graph goes with its history too: a node left out takes the graph, and the history, with it.
                    return !PointersAreWritten(record, 360, null)
                        || (_drawing.Find(record.Owner)?.Type == "ACSH_HISTORY_CLASS" && !IsWritten(record.Owner));
                case "ACSH_HISTORY_CLASS":
                    DwgRecord solid = _drawing.Find(record.Owner);
                    return !PointersAreWritten(record, 360, null)
                        || !IsWritten(record.Owner)
                        || (solid != null && !NamesHistory(solid, record.Handle));
                case "DIMASSOC":
                    return !TiesWrittenObjects(record);
                case "ACDBASSOCNETWORK":
                    return !NetworkIsWhole(record) || !IsWritten(record.Owner);
                case "ACDBASSOCACTION":
                    return !PointersAreWritten(record, 360, "AcDbAssocAction") || !IsWritten(record.Owner);
                case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                case "BLOCKVERTICALCONSTRAINTPARAMETER":
                case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    return !PointersAreWritten(record, 330, "AcDbBlockConstraintParameter", true);
                case "BLOCKUSERPARAMETER":
                    return !PointersAreWritten(record, 330, "AcDbBlockUserParameter", true);
                case "ACDBASSOCVARIABLE":
                case "ACDBASSOC2DCONSTRAINTGROUP":
                case "ACDBASSOCDEPENDENCY":
                case "ACDBASSOCGEOMDEPENDENCY":
                case "ACDBASSOCVALUEDEPENDENCY":
                case "ASSOCDIMDEPENDENCYBODY":
                case "BLOCKPARAMDEPENDENCYBODY":
                case "ACDBASSOCARRAYACTIONBODY":
                case "ACDBASSOCARRAYMODIFYACTIONBODY":
                case "AcDbCenterMarkActionBody":
                case "AcDbCenterLineActionBody":
                case "ACDBASSOCVERTEXACTIONPARAM":
                case "ACDBASSOCEDGEACTIONPARAM":
                    return !IsWritten(record.Owner);
                default:
                    return false;
            }
        }

        private bool NeedsRequiredTables()
        {
            bool anyWithoutHandle = _drawing.WithoutHandle.Count > 0;

            foreach (string name in RequiredTables)
            {
                DwgRecord table = _drawing.Table(name);

                if (
                    table == null
                    || table.Handle == 0
                    || (anyWithoutHandle && table.Records.Exists(r => r.Handle == 0))
                )
                {
                    return true;
                }
            }

            if (
                _drawing.HandleOf("VPORT", "*Active") == 0
                || _drawing.HandleOf("LTYPE", "ByBlock") == 0
                || _drawing.HandleOf("LTYPE", "ByLayer") == 0
                || _drawing.HandleOf("LTYPE", "Continuous") == 0
            )
            {
                return true;
            }

            ulong modelSpace = _drawing.HandleOf("BLOCK_RECORD", "*Model_Space");
            ulong paperSpace = _drawing.HandleOf("BLOCK_RECORD", "*Paper_Space");

            if (
                modelSpace == 0
                || paperSpace == 0
                || !HasBlockEnds(modelSpace)
                || !HasBlockEnds(paperSpace)
                || Root() == null
            )
            {
                return true;
            }

            foreach (DwgRecord block in _drawing.Blocks)
            {
                string blockName = BlockNameOf(block);

                if (blockName.Length > 0 && (_drawing.HandleOf("BLOCK_RECORD", blockName) == 0 || block.Owner == 0))
                {
                    return true;
                }
            }

            return _drawing.Owned.TryGetValue(0, out List<DwgRecord> orphans) && orphans.Count > 0;
        }

        private bool HasBlockEnds(ulong blockRecord) =>
            _drawing.BlockEnds.TryGetValue(blockRecord, out DwgRecord[] ends)
            && ends[0] != null
            && ends[1] != null
            && ends[0].Handle != 0
            && ends[1].Handle != 0;

        /// <summary>
        /// Ensures the drawing carries the nine symbol tables, <c>VPORT *Active</c>, space and user block records,
        /// root dictionary and handles/owners for BLOCKS and ENTITIES records: missing tables, block records, space
        /// blocks and root objects are taken from a <see cref="DxfWriter"/> blank so both writers share one source of
        /// defaults; existing tables are not given extra default records, and complete drawings are left untouched.
        /// </summary>
        private void EnsureRequiredTables()
        {
            if (!NeedsRequiredTables())
            {
                return;
            }

            PastEveryHandle();

            DwgDrawing blank = null;
            DwgDrawing Blank() => blank ?? (blank = DwgDrawing.Parse(new DxfWriter { Version = _version }.ToString()));

            bool needRoot = Root() == null;
            Dictionary<ulong, ulong> handleMap = null;
            ulong plotStylePlaceholder = 0;
            ulong modelLayout = 0;
            ulong paperLayout = 0;

            if (needRoot)
            {
                DwgDrawing seed = Blank();
                handleMap = new Dictionary<ulong, ulong>();

                foreach (DwgRecord obj in seed.Objects)
                {
                    ulong allocated = ++_handseed;
                    handleMap[obj.Handle] = allocated;

                    if (obj.Type == "ACDBPLACEHOLDER")
                    {
                        plotStylePlaceholder = allocated;
                    }
                    else if (obj.Type == "LAYOUT")
                    {
                        string layoutName = obj.Of("AcDbLayout").Text(1).Trim();

                        if (string.Equals(layoutName, "Model", StringComparison.OrdinalIgnoreCase))
                        {
                            modelLayout = allocated;
                        }
                        else if (string.Equals(layoutName, "Layout1", StringComparison.OrdinalIgnoreCase))
                        {
                            paperLayout = allocated;
                        }
                    }
                }
            }
            else
            {
                DwgRecord existingPlaceholder = _drawing.Objects.Find(r =>
                    r.Type == "ACDBPLACEHOLDER" && r.Handle != 0
                );

                if (existingPlaceholder != null)
                {
                    plotStylePlaceholder = existingPlaceholder.Handle;
                }
            }

            foreach (string name in RequiredTables)
            {
                EnsureTable(name, Blank, ref handleMap, plotStylePlaceholder);
            }

            EnsureNamedRecord(_drawing.Table("VPORT"), "VPORT", "*Active", Blank, handleMap);

            // Every drawing of AutoCAD's has these two; a drawing of R12 with empty tables has neither.
            EnsureNamedRecord(_drawing.Table("APPID"), "APPID", "ACAD", Blank, handleMap);
            EnsureNamedRecord(_drawing.Table("STYLE"), "STYLE", "Standard", Blank, handleMap);

            DwgRecord ltypeTable = _drawing.Table("LTYPE");
            EnsureNamedRecord(ltypeTable, "LTYPE", "ByBlock", Blank, handleMap);
            EnsureNamedRecord(ltypeTable, "LTYPE", "ByLayer", Blank, handleMap);
            EnsureNamedRecord(ltypeTable, "LTYPE", "Continuous", Blank, handleMap);

            DwgRecord blockTable = _drawing.Table("BLOCK_RECORD");
            DwgRecord modelRecord = EnsureNamedRecord(blockTable, "BLOCK_RECORD", "*Model_Space", Blank, handleMap);
            DwgRecord paperRecord = EnsureNamedRecord(blockTable, "BLOCK_RECORD", "*Paper_Space", Blank, handleMap);

            EnsureUserBlockRecords(blockTable, Blank);

            EnsureBlockEnds(modelRecord.Handle, "*Model_Space", Blank);
            EnsureBlockEnds(paperRecord.Handle, "*Paper_Space", Blank);

            if (needRoot)
            {
                DwgDrawing seed = Blank();
                handleMap[seed.HandleOf("BLOCK_RECORD", "*Model_Space")] = modelRecord.Handle;
                handleMap[seed.HandleOf("BLOCK_RECORD", "*Paper_Space")] = paperRecord.Handle;

                foreach (DwgRecord obj in seed.Objects)
                {
                    ulong owner = obj.Owner == 0 ? 0 : handleMap[obj.Owner];
                    DwgRecord copy = CloneRecord(obj, handleMap[obj.Handle], owner, handleMap);
                    _drawing.Objects.Add(copy);
                    _drawing.RegisterRecord(copy);
                }

                if (plotStylePlaceholder != 0)
                {
                    string placeholderHex = plotStylePlaceholder.ToString("X", CultureInfo.InvariantCulture);

                    foreach (DwgRecord layer in _drawing.Table("LAYER").Records)
                    {
                        if (!layer.Of("AcDbLayerTableRecord").Has(390))
                        {
                            layer.Body.Add(new KeyValuePair<int, string>(390, placeholderHex));
                        }
                    }
                }

                EnsureLayoutLink(modelRecord, modelLayout);
                EnsureLayoutLink(paperRecord, paperLayout);

                foreach (DwgRecord cls in seed.Classes)
                {
                    string dxfName = cls.Of(null).Text(1).Trim();

                    if (
                        _drawing.Classes.Exists(c =>
                            string.Equals(c.Of(null).Text(1).Trim(), dxfName, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    {
                        continue;
                    }

                    var copy = new DwgRecord { Type = cls.Type };
                    copy.Groups.AddRange(cls.Body);
                    copy.Body = copy.Groups;
                    _drawing.Classes.Add(copy);
                }
            }

            _drawing.EnsureEntityHandlesAndOwners(modelRecord.Handle, paperRecord.Handle, () => ++_handseed);
        }

        private DwgRecord EnsureTable(
            string name,
            Func<DwgDrawing> getBlank,
            ref Dictionary<ulong, ulong> handleMap,
            ulong plotStylePlaceholder
        )
        {
            DwgRecord table = _drawing.Table(name);

            if (table == null)
            {
                DwgDrawing seed = getBlank();

                if (name == "LAYER" && plotStylePlaceholder != 0 && handleMap == null)
                {
                    DwgRecord blankPlaceholder = seed.Objects.Find(r => r.Type == "ACDBPLACEHOLDER");

                    if (blankPlaceholder != null)
                    {
                        handleMap = new Dictionary<ulong, ulong> { { blankPlaceholder.Handle, plotStylePlaceholder } };
                    }
                }

                DwgRecord blankTable = seed.Table(name);
                table = CloneRecord(blankTable, ++_handseed, 0, handleMap);
                _drawing.Tables.Add(table);
                _drawing.RegisterRecord(table);

                foreach (DwgRecord blankRecord in blankTable.Records)
                {
                    CloneTableRecordInto(blankRecord, table, handleMap);
                }

                if (name == "LAYER" && blankTable.Records.Count > 0)
                {
                    AddReferencedTableRecords(table, "LAYER", blankTable.Records[0], handleMap, ReferencedLayerOf);
                }
                else if (name == "STYLE" && blankTable.Records.Count > 0)
                {
                    AddReferencedTableRecords(table, "STYLE", blankTable.Records[0], handleMap, ReferencedStyleOf);
                }

                return table;
            }

            if (table.Handle == 0)
            {
                table.Handle = ++_handseed;
                _drawing.RegisterRecord(table);
                _drawing.DecrementWithoutHandle("TABLE");
            }

            foreach (DwgRecord record in table.Records)
            {
                if (record.Handle == 0)
                {
                    record.Handle = ++_handseed;
                    record.Owner = table.Handle;
                    _drawing.RegisterRecord(record);
                    _drawing.RegisterName(record.Type, record.Of(null).Text(2), record.Handle);
                    _drawing.DecrementWithoutHandle(record.Type);
                }
                else if (record.Owner == 0)
                {
                    record.Owner = table.Handle;
                }
            }

            return table;
        }

        private DwgRecord EnsureNamedRecord(
            DwgRecord table,
            string type,
            string name,
            Func<DwgDrawing> getBlank,
            Dictionary<ulong, ulong> handleMap
        )
        {
            ulong existing = _drawing.HandleOf(type, name);

            if (existing != 0)
            {
                return _drawing.Find(existing);
            }

            DwgDrawing seed = getBlank();
            DwgRecord blankRecord = seed.Find(seed.HandleOf(type, name));
            return CloneTableRecordInto(blankRecord, table, handleMap);
        }

        private void AddReferencedTableRecords(
            DwgRecord table,
            string tableType,
            DwgRecord template,
            Dictionary<ulong, ulong> handleMap,
            Func<DwgRecord, string> nameOf
        )
        {
            foreach (DwgRecord entity in EachEntityRecord())
            {
                string referenced = nameOf(entity);

                if (string.IsNullOrEmpty(referenced) || _drawing.HandleOf(tableType, referenced) != 0)
                {
                    continue;
                }

                CloneTableRecordInto(template, table, handleMap, referenced);
            }
        }

        private IEnumerable<DwgRecord> EachEntityRecord()
        {
            foreach (DwgRecord block in _drawing.Blocks)
            {
                yield return block;

                if (block.Entities == null)
                {
                    continue;
                }

                foreach (DwgRecord entity in block.Entities)
                {
                    foreach (DwgRecord one in SelfAndOwned(entity))
                    {
                        yield return one;
                    }
                }
            }

            foreach (DwgRecord entity in _drawing.Entities)
            {
                foreach (DwgRecord one in SelfAndOwned(entity))
                {
                    yield return one;
                }
            }
        }

        private static IEnumerable<DwgRecord> SelfAndOwned(DwgRecord entity)
        {
            yield return entity;

            if (entity.Owned != null)
            {
                foreach (DwgRecord sub in entity.Owned)
                {
                    yield return sub;
                }
            }

            if (entity.SeqEnd != null)
            {
                yield return entity.SeqEnd;
            }
        }

        private static string ReferencedLayerOf(DwgRecord entity) => entity.Of("AcDbEntity").Text(8).Trim();

        private static string ReferencedStyleOf(DwgRecord entity)
        {
            switch (entity.Type)
            {
                case "TEXT":
                case "ATTRIB":
                case "ATTDEF":
                    return entity.Of("AcDbText").Text(7).Trim();
                case "MTEXT":
                    return entity.Of("AcDbMText").Text(7).Trim();
                case "ACAD_TABLE":
                    return entity.Of("AcDbTable").Text(7).Trim();
                default:
                    return string.Empty;
            }
        }

        private DwgRecord CloneTableRecordInto(
            DwgRecord blankRecord,
            DwgRecord table,
            Dictionary<ulong, ulong> handleMap,
            string overrideName = null
        )
        {
            DwgRecord copy = CloneRecord(blankRecord, ++_handseed, table.Handle, handleMap, overrideName);

            if (overrideName != null && copy.Type == "LAYER" && DxfLayerTableRecord.IsDefpoints(overrideName))
            {
                copy.Body.Add(new KeyValuePair<int, string>(290, "0"));
            }

            table.Records.Add(copy);
            _drawing.RegisterRecord(copy);
            _drawing.RegisterName(copy.Type, copy.Of(null).Text(2), copy.Handle);
            return copy;
        }

        private void EnsureUserBlockRecords(DwgRecord blockTable, Func<DwgDrawing> getBlank)
        {
            DwgRecord blankModel = null;
            bool movedFromZero = false;

            foreach (DwgRecord block in _drawing.Blocks)
            {
                string name = BlockNameOf(block);

                if (name.Length == 0)
                {
                    continue;
                }

                ulong recordHandle = _drawing.HandleOf("BLOCK_RECORD", name);

                if (recordHandle == 0)
                {
                    if (blankModel == null)
                    {
                        DwgDrawing seed = getBlank();
                        blankModel = seed.Find(seed.HandleOf("BLOCK_RECORD", "*Model_Space"));
                    }

                    // Omit handleMap so the *Model_Space layout link (340) is not copied onto user block records.
                    recordHandle = CloneTableRecordInto(blankModel, blockTable, null, name).Handle;
                }

                if (block.Owner == 0 || (block.Owner != recordHandle && _drawing.Find(block.Owner) == null))
                {
                    if (block.Owner == 0)
                    {
                        movedFromZero = true;
                    }

                    _drawing.AttachBlockToRecord(block, recordHandle, () => ++_handseed);
                }
            }

            if (movedFromZero && _drawing.Owned.TryGetValue(0, out List<DwgRecord> orphans))
            {
                orphans.RemoveAll(entity => entity.Container != 0);
            }
        }

        private static string BlockNameOf(DwgRecord block)
        {
            string name = block.Of("AcDbBlockBegin").Text(2).Trim();
            return name.Length > 0 ? name : block.Of(null).Text(2).Trim();
        }

        private void EnsureBlockEnds(ulong blockRecord, string name, Func<DwgDrawing> getBlank)
        {
            if (HasBlockEnds(blockRecord))
            {
                return;
            }

            DwgDrawing seed = getBlank();
            ulong blankOwner = seed.HandleOf("BLOCK_RECORD", name);
            DwgRecord[] pair = seed.BlockEnds[blankOwner];
            DwgRecord begin = CloneRecord(pair[0], ++_handseed, blockRecord, null);
            DwgRecord end = CloneRecord(pair[1], ++_handseed, blockRecord, null);
            begin.Entities = new List<DwgRecord> { end };
            _drawing.Blocks.Add(begin);
            _drawing.BlockEnds[blockRecord] = new[] { begin, end };
            _drawing.RegisterRecord(begin);
            _drawing.RegisterRecord(end);
        }

        private static void EnsureLayoutLink(DwgRecord blockRecord, ulong layoutHandle)
        {
            if (layoutHandle != 0 && !blockRecord.Of(null).Has(340))
            {
                blockRecord.Body.Add(
                    new KeyValuePair<int, string>(340, layoutHandle.ToString("X", CultureInfo.InvariantCulture))
                );
            }
        }

        private static DwgRecord CloneRecord(
            DwgRecord source,
            ulong handle,
            ulong owner,
            Dictionary<ulong, ulong> handleMap,
            string overrideName = null
        )
        {
            var copy = new DwgRecord
            {
                Type = source.Type,
                Handle = handle,
                Owner = owner,
                Paper = source.Paper,
            };

            if (source.Type.StartsWith("TABLE:", StringComparison.Ordinal))
            {
                copy.Records = new List<DwgRecord>();

                foreach (KeyValuePair<int, string> group in source.Groups)
                {
                    if (group.Key == 5)
                    {
                        copy.Groups.Add(
                            new KeyValuePair<int, string>(5, handle.ToString("X", CultureInfo.InvariantCulture))
                        );
                    }
                    else if (group.Key == 330)
                    {
                        copy.Groups.Add(
                            new KeyValuePair<int, string>(330, owner.ToString("X", CultureInfo.InvariantCulture))
                        );
                    }
                    else
                    {
                        copy.Groups.Add(group);
                    }
                }

                copy.Body = new List<KeyValuePair<int, string>>(source.Body);
                return copy;
            }

            foreach (KeyValuePair<int, string> group in source.Body)
            {
                if (overrideName != null && group.Key == 2)
                {
                    copy.Groups.Add(new KeyValuePair<int, string>(2, overrideName));
                    continue;
                }

                if (group.Key == 330 || group.Key == 340 || group.Key == 350 || group.Key == 390)
                {
                    ulong target = DwgRecord.Hex(group.Value);

                    if (handleMap != null && handleMap.TryGetValue(target, out ulong mapped) && mapped != 0)
                    {
                        copy.Groups.Add(
                            new KeyValuePair<int, string>(group.Key, mapped.ToString("X", CultureInfo.InvariantCulture))
                        );
                    }

                    continue;
                }

                copy.Groups.Add(group);
            }

            copy.Body = copy.Groups;
            return copy;
        }

        private void LeaveOutSubUnits(List<DwgRecord> records)
        {
            foreach (string name in new[] { "DIMMZF", "DIMALTMZF", "DIMMZS", "DIMALTMZS" })
            {
                List<KeyValuePair<int, string>> groups = _drawing.Header(name);

                if (
                    groups != null
                    && groups.Count > 0
                    && (groups[0].Key == 40 ? DwgRecord.Double(groups[0].Value) != 100.0 : groups[0].Value.Length > 0)
                )
                {
                    _left["HEADER SUB-UNITS"] = 1;
                }
            }

            int styles = records.FindAll(one => one.Type == "DIMSTYLE" && DwgObjectWriter.HasSubUnits(one)).Count;

            if (styles > 0)
            {
                _left["DIMSTYLE SUB-UNITS"] = styles;
            }
        }

        private byte[] WriteBody(ProgressSteps progress)
        {
            ListClassesOfFields();
            ListClassOfCellStyleMaps();
            AddBookColours();
            ListClassesOfExtensions();

            foreach (DwgRecord one in _drawing.Classes)
            {
                string className = one.Of(null).Text(1).Trim();
                _classNames.Add(className);
                _classNameSet.Add(className);
            }

            // Which records are written: those of a type an encoder knows, the first of each handle, but entities owned by
            // what is left out.
            _objects = new DwgObjectWriter(_drawing, _number, _classNames, _written);
            var records = new List<DwgRecord>();

            // A record with no handle cannot be named by the DWG: it is counted with the types left out.
            foreach (KeyValuePair<string, int> none in _drawing.WithoutHandle)
            {
                _left[none.Key] = none.Value;
            }

            ulong dwgProps = _number >= 1018 ? Entry(null, "DWGPROPS") : 0;

            foreach (DwgRecord record in _drawing.All)
            {
                if (
                    _drawing.Find(record.Handle) != record
                    || record.Type == "ENDTAB"
                    || (dwgProps != 0 && record.Handle == dwgProps && record.Type == "XRECORD")
                    || (_number >= 1024 && DwgObjectWriter.IsOfDxfAlone(record))
                    || (_number >= 1027 && _objects.IsRoundTripOfVisualStyle(record))
                    || (_number >= 1032 && _objects.IsRoundTripOfViewStyle(record))
                    || (_number >= 1018 && _objects.IsRoundTripOfLayerColour(record))
                )
                {
                    continue;
                }

                if (_objects.TypeOf(record) < 0)
                {
                    _left.TryGetValue(record.Type, out int count);
                    _left[record.Type] = count + 1;
                    continue;
                }

                records.Add(record);
                _written.Add(record.Handle);
                _handseed = Math.Max(_handseed, record.Handle);
            }

            // A DWG before R2010 has no field for the sub-units of the header or of a dimension style.
            if (_number < 1024)
            {
                LeaveOutSubUnits(records);
            }

            // Vertices, attributes and SEQENDs whose owner is left out go with it.
            records.RemoveAll(record =>
                (record.Type == "VERTEX" || record.Type == "ATTRIB" || record.Type == "SEQEND")
                && record.Container != 0
                && !_written.Contains(record.Container)
                && _written.Remove(record.Handle)
            );

            // What a dynamic block keeps whole or not at all (as DwgTranscoder.LeaveOutIncompleteGraphs does for a drawing read):
            // a graph that names an expression not written is left out with the expressions it owns, and so is a network that
            // names an action not written, a parameter that points to a dependency or variable not written, and an object of a
            // network whose owner is not written.
            bool left = true;

            while (left)
            {
                left = false;

                foreach (
                    DwgRecord one in records.FindAll(record => _written.Contains(record.Handle) && IsLeftOut(record))
                )
                {
                    left = true;

                    foreach (
                        DwgRecord gone in records.FindAll(record =>
                            record == one || (one.Type == "ACAD_EVALUATION_GRAPH" && record.Owner == one.Handle)
                        )
                    )
                    {
                        if (_written.Remove(gone.Handle))
                        {
                            _left.TryGetValue(gone.Type, out int count);
                            _left[gone.Type] = count + 1;
                        }
                    }
                }

                records.RemoveAll(record => !_written.Contains(record.Handle));
            }

            LeaveOutOrphans(records);

            if (_number < 1024)
            {
                AddCellStyleMaps(records);
            }

            if (_number == 1015)
            {
                AddViewportHeaders(records);
            }

            records.Sort((a, b) => a.Handle.CompareTo(b.Handle));

            var objects = new MemoryStream();
            objects.Write(new byte[] { 0xCA, 0x0D, 0x00, 0x00 }, 0, 4);
            var map = new List<KeyValuePair<ulong, long>>();
            progress?.Stage(0.55, 0.95);

            foreach (DwgRecord record in records)
            {
                progress?.Report(map.Count, records.Count);
                byte[] bytes = _objects.Write(record);
                map.Add(new KeyValuePair<ulong, long>(record.Handle, objects.Position));
                objects.Write(bytes, 0, bytes.Length);

                if (_classNameSet.Contains(record.Type))
                {
                    _classCounts.TryGetValue(record.Type, out int count);
                    _classCounts[record.Type] = count + 1;
                }
            }

            progress?.Stage(0.95, 1.0);
            ulong seed = HeaderSeed();
            _handseed = Math.Max(_handseed + 1, seed);
            int codePage = CodePageNumber(_drawing.HeaderText("DWGCODEPAGE", "ANSI_1252").Trim());
            // The maintenance release AutoCAD 2021 names in a file of each version: 104 for R2004, 226 for R2010, 125 for R2013 and
            // 174 for R2018. A file that names none is refused by AutoCAD where it holds an entity with proxy graphics.
            int maintenance =
                _number >= 1032 ? 174
                : _number == 1027 ? 125
                : _number == 1024 ? 226
                : _number == 1021 ? 174
                : _number == 1018 ? 104
                : _number == 1015 ? 15
                : 0;
            _maintenance = maintenance;
            byte[] objectBytes = objects.ToArray();

            if (_number == 1015)
            {
                return File2000(objectBytes, map, codePage);
            }

            if (_number == 1021)
            {
                return File2007(objectBytes, map, codePage);
            }

            var container = new DwgContainerWriter(_version, maintenance, codePage);
            // The data store holds the bodies of R2013 and later; before it the entity holds its own.
            byte[] store =
                _number >= 1027
                    ? DwgDataStoreWriter.Write(
                        _drawing.AcisData.FindAll(data =>
                            _written.Contains(data.Key) && IsAcis(_drawing.Find(data.Key))
                        )
                    )
                    : null;

            byte[] picture = _drawing.Thumbnail;

            if (picture != null)
            {
                // The first page of the file, as AutoCAD places it: its data begins at 0x120, which the places of the images
                // name; one page, as large as the picture needs.
                byte[] preview = DwgPreview.Build(picture, 0x120);
                container.Add("AcDb:Preview", preview, 9, (preview.Length + 0x3FF) & ~0x3FF, false);
            }

            if (store != null)
            {
                container.Add("AcDb:AcDsPrototype_1b", store, 11, 0x7400, true);
            }

            if (picture == null)
            {
                container.Add("AcDb:Preview", DwgPreview.Build(null, 0), 9, 0x400, false);
            }

            byte[] appInfo = AppInfo();
            container.Add("AcDb:AppInfo", appInfo, 10, Math.Max(0x180, (appInfo.Length + 0x7F) & ~0x7F), false);
            byte[] summary = DwgSummaryInfo.Write(_drawing, _number >= 1021);
            container.Add("AcDb:SummaryInfo", summary, 12, DwgSummaryInfo.PageSize(summary), false);
            container.Add(
                "AcDb:RevHistory",
                new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 },
                8,
                0x7400,
                true
            );
            container.Add("AcDb:AcDbObjects", objectBytes, 7, 0x7400, true);
            container.Add("AcDb:ObjFreeSpace", FreeSpace(map.Count), 6, 0x7400, true);
            container.Add("AcDb:Template", Template(), 5, 0x7400, true);
            container.Add("AcDb:Handles", ObjectMap(map), 4, 0x7400, true);
            container.Add("AcDb:Classes", Classes(), 3, 0x7400, true);
            container.Add("AcDb:AuxHeader", AuxHeader(maintenance), 2, 0x7400, true);
            container.Add("AcDb:Header", Header(), 1, 0x7400, true);
            return container.ToArray();
        }

        /// <summary>
        /// The file of AutoCAD 2007, in the container of <see cref="DwgContainerWriter21"/>: the sections of the later
        /// versions, the application information and the summary information among them, and not the history of the applications;
        /// the preview is written where the drawing has a picture. AutoCAD stores the application information, its
        /// history and the summary information unpacked (coding 1) with parity bytes made from what its own memory held, which
        /// no other program can write and AutoCAD 2021 checks; the section map says how each section is coded, and AutoCAD reads
        /// the application information and the summary information as well when they are coded 4, compressed with Reed-Solomon
        /// codes of its own kind, as the header is.
        /// </summary>
        private byte[] File2007(byte[] objects, List<KeyValuePair<ulong, long>> map, int codePage)
        {
            var container = new DwgContainerWriter21(codePage);
            byte[] picture = _drawing.Thumbnail;

            if (picture != null)
            {
                // The preview comes first and names the place of its pictures in the file, which the pages after it decide
                // by their number: it is made again once the others are added, as long as the one it stands for.
                byte[] preview = DwgPreview.Build(picture, 0);
                container.Add("AcDb:Preview", preview, (preview.Length + 0x3FF) & ~0x3FF, 1);
            }

            container.Add("AcDb:AppInfo", AppInfo(), DwgContainerWriter21.LargePage, 4);
            byte[] summary = DwgSummaryInfo.Write(_drawing, true);
            container.Add("AcDb:SummaryInfo", summary, DwgSummaryInfo.PageSize(summary), 4);
            container.Add("AcDb:RevHistory", new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 }, 0x1000, 4);
            container.Add("AcDb:AcDbObjects", objects, DwgContainerWriter21.LargePage, 4);
            container.Add("AcDb:ObjFreeSpace", FreeSpace(map.Count), DwgContainerWriter21.LargePage, 4);
            container.Add("AcDb:Template", Template(), 0x400, 4);
            container.Add("AcDb:Handles", ObjectMap(map), DwgContainerWriter21.LargePage, 4);
            container.Add("AcDb:Classes", Classes(), DwgContainerWriter21.LargePage, 4);
            container.Add("AcDb:AuxHeader", AuxHeader(_maintenance), 0x800, 4);
            container.Add("AcDb:Header", Header(), 0x800, 4);

            if (picture != null)
            {
                container.Replace("AcDb:Preview", DwgPreview.Build(picture, container.PreviewAddress()));
            }

            return container.ToArray();
        }

        /// <summary>
        /// The file of AutoCAD 2000: no pages, the sections one after the other as the file header's locators name them. The
        /// file header (0x61 bytes: the version, the place of the preview, the code page, six locators of a section's number,
        /// place and size, a check sum and a sentinel), the auxiliary header, the preview, the header variables, the classes,
        /// the objects with the places of the object map as places in the file, the object map and the template; no free
        /// space, as AutoCAD writes none.
        /// </summary>
        private byte[] File2000(byte[] objects, List<KeyValuePair<ulong, long>> map, int codePage)
        {
            byte[] auxiliary = AuxHeader(_maintenance);
            byte[] picture = _drawing.Thumbnail;
            long auxiliaryAt = 0x61;
            long previewAt = auxiliaryAt + auxiliary.Length;
            byte[] preview = picture != null ? DwgPreview.Build(picture, previewAt) : DwgPreview.BuildEmpty(previewAt);
            long variablesAt = previewAt + preview.Length;
            byte[] variables = Header();
            long classesAt = variablesAt + variables.Length;
            byte[] classes = Classes();
            long objectsAt = classesAt + classes.Length;
            var places = new List<KeyValuePair<ulong, long>>(map.Count);

            foreach (KeyValuePair<ulong, long> one in map)
            {
                places.Add(new KeyValuePair<ulong, long>(one.Key, objectsAt + one.Value));
            }

            long mapAt = objectsAt + objects.Length;
            byte[] objectMap = ObjectMap(places);
            long templateAt = mapAt + objectMap.Length;
            byte[] template = Template();

            var head = new byte[0x61];
            Encoding.ASCII.GetBytes(_version).CopyTo(head, 0);
            head[0x0B] = (byte)_maintenance;
            head[0x0C] = 1;
            Long(head, 0x0D, (int)previewAt);
            head[0x11] = DwgContainerWriter.SavedByVersion;
            head[0x12] = DwgContainerWriter.SavedByMaintenance;
            head[0x13] = (byte)codePage;
            head[0x14] = (byte)(codePage >> 8);
            Long(head, 0x15, 6);
            long[][] locators =
            {
                new[] { 0L, variablesAt, variables.Length },
                new[] { 1L, classesAt, classes.Length },
                new[] { 2L, mapAt, objectMap.Length },
                new[] { 3L, 0L, 0L },
                new[] { 4L, templateAt, template.Length },
                new[] { 5L, auxiliaryAt, auxiliary.Length },
            };

            for (int i = 0; i < locators.Length; i++)
            {
                int at = 0x19 + 9 * i;
                head[at] = (byte)locators[i][0];
                Long(head, at + 1, (int)locators[i][1]);
                Long(head, at + 5, (int)locators[i][2]);
            }

            // The check sum of the header up to it, with the mask of six locators (0x8461), then the sentinel.
            int crc = DwgCrc.Of(head, 0, 0x4F, 0) ^ 0x8461;
            head[0x4F] = (byte)crc;
            head[0x50] = (byte)(crc >> 8);
            new byte[]
            {
                0x95,
                0xA0,
                0x4E,
                0x28,
                0x99,
                0x82,
                0x1A,
                0xE5,
                0x5E,
                0x41,
                0xE0,
                0x5F,
                0x9D,
                0x3A,
                0x4D,
                0x00,
            }.CopyTo(head, 0x51);

            var file = new MemoryStream();

            foreach (
                byte[] part in new[] { head, auxiliary, preview, variables, classes, objects, objectMap, template }
            )
            {
                file.Write(part, 0, part.Length);
            }

            return file.ToArray();
        }

        private static void Long(byte[] bytes, int at, int value)
        {
            for (int i = 0; i < 4; i++)
            {
                bytes[at + i] = (byte)(value >> (8 * i));
            }
        }

        /// <summary>Whether a record is a REGION, a 3DSOLID or a BODY, whose ACIS data the data store holds.</summary>
        private static bool IsAcis(DwgRecord record) =>
            record != null
            && (
                record.Type == "REGION"
                || record.Type == "3DSOLID"
                || record.Type == "BODY"
                || DwgObjectWriter.IsSurface(record.Type)
                || record.Raw?.Entity != null
            );

        internal static int CodePageNumber(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return 30;
            }

            switch (name.Trim().ToUpperInvariant())
            {
                case "ASCII":
                    return 1;
                case "ISO8859-1":
                case "ISO8859_1":
                    return 2;
                case "ISO8859-2":
                case "ISO8859_2":
                    return 3;
                case "ISO8859-3":
                case "ISO8859_3":
                    return 4;
                case "ISO8859-4":
                case "ISO8859_4":
                    return 5;
                case "ISO8859-5":
                case "ISO8859_5":
                    return 6;
                case "ISO8859-6":
                case "ISO8859_6":
                    return 7;
                case "ISO8859-7":
                case "ISO8859_7":
                    return 8;
                case "ISO8859-8":
                case "ISO8859_8":
                    return 9;
                case "ISO8859-9":
                case "ISO8859_9":
                    return 10;
                case "DOS437":
                    return 11;
                case "DOS850":
                    return 12;
                case "DOS852":
                    return 13;
                case "DOS855":
                    return 14;
                case "DOS857":
                    return 15;
                case "DOS860":
                    return 16;
                case "DOS861":
                    return 17;
                case "DOS863":
                    return 18;
                case "DOS864":
                    return 19;
                case "DOS865":
                    return 20;
                case "DOS869":
                    return 21;
                case "DOS932":
                    return 22;
                case "MACINTOSH":
                    return 23;
                case "BIG5":
                    return 24;
                case "KSC5601":
                    return 25;
                case "JOHAB":
                    return 26;
                case "DOS866":
                    return 27;
                case "ANSI_1250":
                    return 28;
                case "ANSI_1251":
                    return 29;
                case "ANSI_1252":
                    return 30;
                case "GB2312":
                    return 31;
                case "ANSI_1253":
                    return 32;
                case "ANSI_1254":
                    return 33;
                case "ANSI_1255":
                    return 34;
                case "ANSI_1256":
                    return 35;
                case "ANSI_1257":
                    return 36;
                case "ANSI_874":
                    return 37;
                case "ANSI_932":
                    return 38;
                case "ANSI_936":
                    return 39;
                case "ANSI_949":
                    return 40;
                case "ANSI_950":
                    return 41;
                case "ANSI_1361":
                    return 42;
                case "ANSI_1200":
                    return 43;
                case "ANSI_1258":
                    return 44;
                default:
                    return 30;
            }
        }

        /// <summary>
        /// A section between two sentinels: the start sentinel, the size of the data, from R2010 a long of 0 more, the data,
        /// the check sum of the size and the data, the end sentinel.
        /// </summary>
        private byte[] Framed(byte[] start, byte[] data, byte[] end, bool trailer)
        {
            var section = new MemoryStream();
            section.Write(start, 0, 16);
            var sized = new MemoryStream();
            Long(sized, data.Length);

            if (_number >= 1024)
            {
                Long(sized, 0);
            }

            sized.Write(data, 0, data.Length);
            byte[] summed = sized.ToArray();
            int crc = DwgCrc.Of(summed, 0, summed.Length, DwgCrc.Seed);
            section.Write(summed, 0, summed.Length);
            section.WriteByte((byte)crc);
            section.WriteByte((byte)(crc >> 8));
            section.Write(end, 0, 16);

            if (trailer)
            {
                section.Write(new byte[8], 0, 8);
            }

            return section.ToArray();
        }

        private static void Long(Stream stream, int value)
        {
            stream.WriteByte((byte)value);
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 24));
        }

        private static void Long64(Stream stream, long value)
        {
            Long(stream, (int)value);
            Long(stream, (int)(value >> 32));
        }

        /// <summary>
        /// The data of a section from R2007 as an object holds it: the size in bits up to the handles, the data, the texts in
        /// their stream with its size and flag, then the handles; padded to whole bytes.
        /// </summary>
        private static byte[] Merged(DwgBitWriter data, DwgBitWriter strings, DwgBitWriter handles)
        {
            var body = new DwgBitWriter();
            body.Append(data);
            long size = strings.Position;

            if (size > 0)
            {
                body.Append(strings);

                if (size >= 0x8000)
                {
                    body.RawShort((int)(size >> 15));
                    body.RawShort((int)(size & 0x7FFF) | 0x8000);
                }
                else
                {
                    body.RawShort((int)size);
                }
            }

            body.Bit(size > 0);
            var whole = new DwgBitWriter();
            whole.RawLong((int)(body.Position + 32));
            whole.Append(body);

            if (handles != null)
            {
                whole.Append(handles);
            }

            whole.PadToByte();
            return whole.ToArray();
        }

        private byte[] Classes()
        {
            var data = new DwgBitWriter();
            var strings = new DwgBitWriter();
            bool r2007 = _number >= 1021;
            int highest = 499 + _drawing.Classes.Count;

            if (r2007)
            {
                data.BitLong(highest);
                data.Bit(true);
            }
            else if (_number >= 1018)
            {
                data.BitShort(highest);
                data.RawChar(0);
                data.RawChar(0);
                data.Bit(true);
            }

            for (int i = 0; i < _drawing.Classes.Count; i++)
            {
                DwgGroups one = _drawing.Classes[i].Of(null);
                string name = one.Text(1).Trim();
                data.BitShort(500 + i);
                data.BitShort(one.Int(90));
                Text(data, strings, one.Text(3));
                Text(data, strings, one.Text(2));
                Text(data, strings, name);
                data.Bit(one.Int(280) != 0);
                data.BitShort(one.Int(281) != 0 ? 0x1F2 : 0x1F3);

                if (_number >= 1018)
                {
                    _classCounts.TryGetValue(name, out int count);
                    data.BitLong(count);
                    int[] release = ClassRelease(name);
                    data.BitLong(release[0]);
                    data.BitLong(release[1]);
                    data.BitLong(0);
                    data.BitLong(0);
                }
            }

            byte[] bytes = r2007 ? Merged(data, strings, null) : Padded(data);
            return Framed(ClassesStart, bytes, ClassesEnd, _number >= 1018);
        }

        /// <summary>
        /// The version and maintenance release a class carries, as AutoCAD 2021 writes them for the classes of its test
        /// drawings (the release that brought the class); for another class those of the file.
        /// </summary>
        private int[] ClassRelease(string name)
        {
            // In its files of R2007 AutoCAD 2021 gives the table cell styles the release of the scale, not of the file.
            if (_number == 1021 && name.ToUpperInvariant() == "CELLSTYLEMAP")
            {
                return new[] { 27, 1 };
            }

            switch (name.ToUpperInvariant())
            {
                case "ACDBDICTIONARYWDFLT":
                    return new[] { 22, 42 };
                case "DICTIONARYVAR":
                case "SORTENTSTABLE":
                case "IMAGE":
                case "IMAGEDEF":
                case "IMAGEDEF_REACTOR":
                    return new[] { 20, 0 };
                case "MATERIAL":
                case "DBCOLOR":
                    return new[] { 23, 14 };
                case "VISUALSTYLE":
                    return new[] { 26, 0 };
                case "SCALE":
                case "TABLEGEOMETRY":
                case "DATALINK":
                    return new[] { 27, 1 };
                case "ACAD_TABLE":
                case "TABLESTYLE":
                case "FIELD":
                case "FIELDLIST":
                    return new[] { 25, 20 };
                case "TABLECONTENT":
                    return new[] { 25, 21 };
                case "ACDBASSOCPERSSUBENTMANAGER":
                    return new[] { 27, 174 };
                default:
                    return new[]
                    {
                        DwgContainerWriter.DwgVersionNumber(_version),
                        _number >= 1032 || _number == 1021 ? 174 : 0,
                    };
            }
        }

        private static byte[] Padded(DwgBitWriter data)
        {
            data.PadToByte();
            return data.ToArray();
        }

        private void Text(DwgBitWriter data, DwgBitWriter strings, string text)
        {
            text = text ?? string.Empty;

            if (_number >= 1021)
            {
                strings.TextUnicode(text);
            }
            else
            {
                data.Text(_drawing.PageBytes(text));
            }
        }

        /// <summary>
        /// The object map: pages of at most 2032 bytes, each its size as a big-endian short, then for each object the step
        /// of its handle and of its offset from the last of the page as modular chars, then the check sum big-endian; an
        /// empty page ends it.
        /// </summary>
        private static byte[] ObjectMap(List<KeyValuePair<ulong, long>> map)
        {
            var section = new MemoryStream();
            int at = 0;

            while (true)
            {
                var page = new DwgBitWriter();
                page.RawChar(0);
                page.RawChar(0);
                ulong handle = 0;
                long offset = 0;

                while (at < map.Count)
                {
                    var entry = new DwgBitWriter();
                    entry.ModularChar((long)(map[at].Key - handle), false);
                    entry.ModularChar(map[at].Value - offset);

                    if ((page.Position / 8) + (entry.Position / 8) > 2030)
                    {
                        break;
                    }

                    page.Append(entry);
                    handle = map[at].Key;
                    offset = map[at].Value;
                    at++;
                }

                byte[] bytes = page.ToArray();
                bytes[0] = (byte)(bytes.Length >> 8);
                bytes[1] = (byte)bytes.Length;
                int crc = DwgCrc.Of(bytes, 0, bytes.Length, DwgCrc.Seed);
                section.Write(bytes, 0, bytes.Length);
                section.WriteByte((byte)(crc >> 8));
                section.WriteByte((byte)crc);

                if (bytes.Length == 2)
                {
                    return section.ToArray();
                }
            }
        }

        private static byte[] AppInfo()
        {
            string version = AppVersionOverride ?? typeof(DwgFileWriter).Assembly.GetName().Version.ToString();
            var info = new MemoryStream();
            Long(info, 3);
            Unicode(info, "AppInfoDataList");
            Long(info, 3);
            info.Write(new byte[16], 0, 16);
            Unicode(info, version);
            info.Write(new byte[16], 0, 16);
            Unicode(info, "Written by GeometryHelper");
            info.Write(new byte[16], 0, 16);
            Unicode(
                info,
                "<ProductInformation name =\"GeometryHelper\" build_version=\""
                    + version
                    + "\" registry_version=\""
                    + version
                    + "\" install_id_string=\"GeometryHelper\" registry_localeID=\"1033\"/>"
            );
            return info.ToArray();
        }

        /// <summary>A text as the small sections hold it: a short of the count of UTF-16 characters with the closing zero, the characters and the zero.</summary>
        private static void Unicode(Stream stream, string text)
        {
            stream.WriteByte((byte)(text.Length + 1));
            stream.WriteByte((byte)((text.Length + 1) >> 8));
            byte[] bytes = Encoding.Unicode.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
            stream.WriteByte(0);
        }

        private byte[] FreeSpace(int count)
        {
            var space = new MemoryStream();
            Julian(_drawing.HeaderText("TDUUPDATE", "0"), out int day, out int milliseconds);

            if (_number == 1021)
            {
                // The form AutoCAD 2021 writes into a file of R2007: two longs of 0xFFFF0000 and the numbers of 32 bits.
                Long(space, -65536);
                Long(space, -65536);
                Long(space, day);
                Long(space, milliseconds);
                Long(space, 0);
                space.WriteByte(4);

                foreach (int value in new[] { 0x32, 0, 0x64, 0, 0x200, 0, -1, 0 })
                {
                    Long(space, value);
                }

                return space.ToArray();
            }

            Long64(space, 0);
            Long64(space, count);
            Long(space, day);
            Long(space, milliseconds);
            space.WriteByte(4);

            foreach (long value in new long[] { 0x32, 0, 0x64, 0, 0x200, 0, 0xFFFFFFFF, 0 })
            {
                Long64(space, value);
            }

            return space.ToArray();
        }

        internal static void Julian(string value, out int day, out int milliseconds)
        {
            double julian = DwgRecord.Double(value);

            if (double.IsNaN(julian) || double.IsInfinity(julian) || julian < 0.0 || julian >= int.MaxValue)
            {
                day = 0;
                milliseconds = 0;
                return;
            }

            day = (int)Math.Floor(julian);
            milliseconds = (int)Math.Round((julian - day) * 86400000.0);

            if (milliseconds >= 86400000)
            {
                day = day < int.MaxValue ? day + 1 : day;
                milliseconds = 0;
            }
            else if (milliseconds < 0)
            {
                milliseconds = 0;
            }
        }

        private byte[] Template()
        {
            var template = new MemoryStream();
            int measurement = DwgRecord.Int(_drawing.HeaderText("MEASUREMENT", "1"));
            string description = _drawing.TemplateDescription ?? string.Empty;

            // The description: from R2007 a count of UTF-16 characters, its closing nought among them, then the characters;
            // before, a count of bytes in the drawing's code page, nought for none, then the bytes and their closing nought.
            // Clamped to 16-bit ushort.MaxValue units so count never wraps and corrupts $MEASUREMENT.
            byte[] text;

            if (_number >= 1021)
            {
                if (description.Length >= ushort.MaxValue)
                {
                    GeometryHelperLog.Warn(
                        "DwgWriter: template description ("
                            + description.Length.ToString(CultureInfo.InvariantCulture)
                            + " chars) exceeds 16-bit DWG limit "
                            + (ushort.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
                            + " and was truncated."
                    );
                    description = description.Substring(
                        0,
                        DwgBitWriter.ClampUtf16Length(description, ushort.MaxValue - 1)
                    );
                }

                text = Encoding.Unicode.GetBytes(description + "\0");
            }
            else if (description.Length == 0)
            {
                text = new byte[0];
            }
            else
            {
                byte[] raw = _drawing.PageBytes(description);
                int len = Math.Min(raw.Length, ushort.MaxValue - 1);

                if (raw.Length > ushort.MaxValue - 1)
                {
                    GeometryHelperLog.Warn(
                        "DwgWriter: template description ("
                            + raw.Length.ToString(CultureInfo.InvariantCulture)
                            + " bytes) exceeds 16-bit DWG limit "
                            + (ushort.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
                            + " and was truncated."
                    );
                }

                text = new byte[len + 1];
                Buffer.BlockCopy(raw, 0, text, 0, len);
            }

            int count = _number >= 1021 ? text.Length / 2 : text.Length;
            template.WriteByte((byte)count);
            template.WriteByte((byte)(count >> 8));
            template.Write(text, 0, text.Length);

            template.WriteByte((byte)measurement);
            template.WriteByte(0);
            return template.ToArray();
        }

        private byte[] AuxHeader(int maintenance)
        {
            var aux = new MemoryStream();
            int version = DwgContainerWriter.DwgVersionNumber(_version);
            Action<int> release = value =>
            {
                if (_number > 1027)
                {
                    Long(aux, value);
                }
                else
                {
                    aux.WriteByte((byte)value);
                    aux.WriteByte(0);
                }
            };
            // AutoCAD 2021 names itself, 33 and 174, where the application comes first and last, and the version of the file
            // between them (23 and 15 in R2000, 25 and 104 in R2004, 29 and 226 in R2010, 31 and 125 in R2013).
            aux.WriteByte(0xFF);
            aux.WriteByte(0x77);
            aux.WriteByte(0x01);
            Short(aux, DwgContainerWriter.SavedByVersion);
            release(DwgContainerWriter.SavedByMaintenance);
            Long(aux, 1);
            Long(aux, -1);
            Short(aux, 1);
            Short(aux, 0);
            Long(aux, 0);

            if (_number == 1021)
            {
                // A file of R2007 AutoCAD 2021 wrote names its own version, 27 and 50, between two of the application, 33 and 174.
                Short(aux, 27);
                Short(aux, 50);
            }
            else
            {
                Short(aux, version);
                release(maintenance);
            }

            Short(aux, DwgContainerWriter.SavedByVersion);
            release(DwgContainerWriter.SavedByMaintenance);
            // Where the specification has the shorts 5, 0x893, 5, 0x893 AutoCAD 2021 writes 0; then 0 and 1, and five longs
            // of which it sets three as below.
            Short(aux, 0);
            Short(aux, 0);
            Short(aux, 0);
            Short(aux, 0);
            Short(aux, 0);
            Short(aux, 1);
            Long(aux, 0);
            Long(aux, 0);
            Long(aux, 0);
            Long(aux, 0x100);
            Long(aux, 0x10001);
            Julian(_drawing.HeaderText("TDUCREATE", "0"), out int createDay, out int createMs);
            Julian(_drawing.HeaderText("TDUUPDATE", "0"), out int updateDay, out int updateMs);
            Long(aux, createDay);
            Long(aux, createMs);
            Long(aux, updateDay);
            Long(aux, updateMs);
            Long(aux, _handseed <= 0x7FFFFFFF ? (int)_handseed : -1);
            Long(aux, 0);
            Short(aux, 0);
            Short(aux, 1);
            Long(aux, 0);
            Long(aux, 0);
            Long(aux, 0);
            Long(aux, 1);

            for (int i = 0; i < 4; i++)
            {
                Long(aux, 0);
            }

            return aux.ToArray();
        }

        private static void Short(Stream stream, int value)
        {
            stream.WriteByte((byte)value);
            stream.WriteByte((byte)(value >> 8));
        }

        /// <summary>The header variables in the order of <see cref="DwgHeaderVariables.Layout"/>, each from the DXF header.</summary>
        private byte[] Header()
        {
            var data = new DwgBitWriter();
            var strings = new DwgBitWriter();
            var handles = new DwgBitWriter();
            bool r2007 = _number >= 1021;
            DwgBitWriter handleStream = r2007 ? handles : data;
            var values = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (string item in DwgHeaderVariables.Layout.Split(';'))
            {
                string entry = item;
                string guard = entry.Substring(0, entry.IndexOf(' '));

                if (guard[0] == '-' || guard[guard.Length - 1] == '+')
                {
                    entry = entry.Substring(guard.Length + 1);
                    bool from = guard[guard.Length - 1] == '+';
                    int bound = int.Parse(
                        from ? guard.Substring(0, guard.Length - 1) : guard.Substring(1),
                        CultureInfo.InvariantCulture
                    );

                    if (from ? _number < bound : _number >= bound)
                    {
                        continue;
                    }
                }

                int split = entry.IndexOf(' ');
                string code = entry.Substring(0, split);
                string name = entry.Substring(split + 1);
                int condition = code.IndexOf('?');

                if (condition > 0)
                {
                    string[] parts = code.Substring(condition + 1).Split('=');
                    code = code.Substring(0, condition);

                    if (
                        !values.TryGetValue(parts[0], out int given)
                        || given != int.Parse(parts[1], CultureInfo.InvariantCulture)
                    )
                    {
                        continue;
                    }
                }

                switch (code)
                {
                    case "B":
                        data.Bit(Int(name) != 0);
                        break;
                    case "BS":
                        values[name] = Int(name);
                        data.BitShort(values[name]);
                        break;
                    case "BL":
                        data.BitLong(name == "_FLAGS" ? Flags() : Int(name));
                        break;
                    case "BLL":
                        long.TryParse(
                            Value(name, "0").Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out long wide
                        );

                        if (wide < 0)
                        {
                            wide = 0;
                        }
                        else if (wide > 0x00FFFFFFFFFFFFFFL)
                        {
                            wide = 0x00FFFFFFFFFFFFFFL;
                        }

                        data.BitLongLong(wide);
                        break;
                    case "RC":
                        data.RawChar(Int(name));
                        break;
                    case "BD":
                        data.BitDouble(Real(name));
                        break;
                    case "TV":
                    {
                        string textValue = Unnamed.TryGetValue(name, out object text)
                            ? (string)text
                            : DxfReader.Carets(Value(name, string.Empty));

                        if (
                            name == "HYPERLINKBASE"
                            && textValue.Length == 0
                            && _number >= 1018
                            && !DwgSummaryInfo.HasHeaderPropertyVariables(_drawing)
                        )
                        {
                            textValue = DwgSummaryInfo.ReadDwgProps(_drawing)?.HyperlinkBase ?? string.Empty;
                        }

                        Text(data, strings, textValue);
                        break;
                    }
                    case "H":
                        handleStream.Handle(5, Reference(name));
                        break;
                    case "HS":
                        data.Handle(0, _handseed);
                        break;
                    case "CMC":
                        WriteColour(data, strings, name);
                        break;
                    case "3BD":
                        data.Point3(Point(name, 3));
                        break;
                    case "2RD":
                        data.RawPoint2(Point(name, 2));
                        break;
                    case "DT":
                        Julian(Value(name, "0"), out int day, out int milliseconds);
                        data.BitLong(day);
                        data.BitLong(milliseconds);
                        break;
                }
            }

            // What AutoCAD writes after the last value the specification names, in a file of R2000 as in the later ones.
            if (_number >= 1015)
            {
                data.BitShort(-1);
                data.BitShort(-1);
                data.BitShort(-1);
                data.BitShort(-1);
                data.BitLong(0);
                data.BitLong(0);
                data.Bit(false);
            }

            byte[] bytes = r2007 ? Merged(data, strings, handles) : Padded(data);
            return Framed(HeaderStart, bytes, HeaderEnd, false);
        }

        private void WriteColour(DwgBitWriter data, DwgBitWriter strings, string name)
        {
            int index = Int(name);

            if (_number < 1018)
            {
                data.BitShort(index);
                return;
            }

            DxfColor trueColor = name == "CECOLOR" ? _drawing.CurrentTrueColor : null;

            if (trueColor != null && trueColor.IsByColor)
            {
                data.BitShort(0);
                data.BitLong(unchecked((int)0xC2000000) | (trueColor.ColorValue & 0xFFFFFF));
                string bookName = trueColor.ColorName;
                int split = !string.IsNullOrEmpty(bookName) ? bookName.IndexOf('$') : -1;

                if (split < 0)
                {
                    data.RawChar(0);
                    return;
                }

                data.RawChar(3);
                Text(data, strings, bookName.Substring(split + 1));
                Text(data, strings, bookName.Substring(0, split));
                return;
            }

            data.BitShort(0);
            data.BitLong(
                index == 256 ? unchecked((int)0xC0000000)
                : index == 0 ? unchecked((int)0xC1000000)
                : unchecked((int)0xC3000000) | (index & 0xFF)
            );
            data.RawChar(0);
        }

        private string Value(string name, string otherwise) => _drawing.HeaderText(name, otherwise);

        private int Int(string name)
        {
            if (Unnamed.TryGetValue(name, out object value))
            {
                return value is int number ? number : 0;
            }

            // ISOLINES is in no DXF of AutoCAD: one set in a drawing without it in its header is a variable of the objects,
            // and one read of a DWG is kept beside the text.
            if (name == "ISOLINES" && _drawing.Header(name) == null)
            {
                if (_drawing.Isolines is int read)
                {
                    return read;
                }

                DwgRecord variable = _drawing.Find(Entry("AcDbVariableDictionary", name));

                foreach (KeyValuePair<int, string> group in variable?.Body ?? new List<KeyValuePair<int, string>>())
                {
                    if (group.Key == 1)
                    {
                        return DwgRecord.Int(group.Value);
                    }
                }
            }

            return DwgRecord.Int(Value(name, Default(name)));
        }

        private double Real(string name)
        {
            if (Unnamed.TryGetValue(name, out object value))
            {
                return value is double number ? number : 0.0;
            }

            if (_drawing.Header(name) == null)
            {
                return DwgRecord.Double(Default(name));
            }

            double real = DwgRecord.Double(Value(name, "0"));
            return name == "ANGBASE" ? real * Math.PI / 180.0 : real;
        }

        /// <summary>The value of a variable the DXF does not give, as AutoCAD 2021 gives a new drawing; 0 where it has none.</summary>
        private static string Default(string name) => DefaultValues.TryGetValue(name, out string value) ? value : "0";

        private static Dictionary<string, string> ParseDefaults()
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (string pair in Defaults.Split(';'))
            {
                int split = pair.IndexOf('=');
                values[pair.Substring(0, split)] = pair.Substring(split + 1);
            }

            return values;
        }

        private double[] Point(string name, int count)
        {
            var point = new double[count];
            List<KeyValuePair<int, string>> groups = _drawing.Header(name);

            if (groups != null)
            {
                for (int i = 0; i < Math.Min(count, groups.Count); i++)
                {
                    point[i] = DwgRecord.Double(groups[i].Value);
                }

                return point;
            }

            // A point the DXF does not give, as a new drawing has it: the axes of the world, empty extents, the limits of
            // 12 by 9.
            switch (name)
            {
                case "UCSXDIR":
                case "PUCSXDIR":
                    point[0] = 1.0;
                    break;
                case "UCSYDIR":
                case "PUCSYDIR":
                    point[1] = 1.0;
                    break;
                case "EXTMIN":
                case "PEXTMIN":
                    point[0] = point[1] = point[2] = 1E20;
                    break;
                case "EXTMAX":
                case "PEXTMAX":
                    point[0] = point[1] = point[2] = -1E20;
                    break;
                case "LIMMAX":
                case "PLIMMAX":
                    point[0] = 12.0;
                    point[1] = 9.0;
                    break;
            }

            return point;
        }

        /// <summary>The flags of the lineweight, the end caps and joins, and the switches that DXF gives as variables of their own.</summary>
        private int Flags()
        {
            int flags = DwgObjectWriter.LineWeightIndex(DwgRecord.Int(Value("CELWEIGHT", "-1")));
            flags |= (DwgRecord.Int(Value("ENDCAPS", "0")) & 3) << 5;
            flags |= (DwgRecord.Int(Value("JOINSTYLE", "0")) & 3) << 7;
            flags |= DwgRecord.Int(Value("LWDISPLAY", "0")) == 0 ? 0x200 : 0;
            flags |= DwgRecord.Int(Value("XEDIT", "1")) == 0 ? 0x400 : 0;
            flags |= DwgRecord.Int(Value("EXTNAMES", "1")) != 0 ? 0x800 : 0;
            flags |= DwgRecord.Int(Value("PSTYLEMODE", "1")) != 0 ? 0x2000 : 0;
            flags |= DwgRecord.Int(Value("OLESTARTUP", "0")) != 0 ? 0x4000 : 0;
            return flags;
        }

        /// <summary>The handle a header variable names: a table record by name, a table, a dictionary of the root, a block; 0 where it names none written.</summary>
        private ulong Reference(string name)
        {
            ulong handle = 0;

            switch (name)
            {
                case "CLAYER":
                    handle = _drawing.HandleOf("LAYER", Value(name, "0"));
                    break;
                case "TEXTSTYLE":
                case "DIMTXSTY":
                    handle = _drawing.HandleOf("STYLE", Value(name, "Standard"));
                    break;
                case "CELTYPE":
                    handle = _drawing.HandleOf("LTYPE", Value(name, "ByLayer"));
                    break;
                case "DIMLTYPE":
                case "DIMLTEX1":
                case "DIMLTEX2":
                    handle = _drawing.HandleOf("LTYPE", Value(name, string.Empty));
                    break;
                case "DIMSTYLE":
                    handle = _drawing.HandleOf("DIMSTYLE", Value(name, "Standard"));
                    break;
                case "CMLSTYLE":
                    handle = Entry("ACAD_MLINESTYLE", Value(name, "Standard"));
                    break;
                case "UCSNAME":
                case "PUCSNAME":
                case "UCSORTHOREF":
                case "PUCSORTHOREF":
                case "UCSBASE":
                case "PUCSBASE":
                    handle = _drawing.HandleOf("UCS", Value(name, string.Empty));
                    break;
                case "DIMLDRBLK":
                case "DIMBLK":
                case "DIMBLK1":
                case "DIMBLK2":
                    handle = _drawing.HandleOf("BLOCK_RECORD", Value(name, string.Empty));
                    break;
                case "CMATERIAL":
                case "INTERFEREOBJVS":
                case "INTERFEREVPVS":
                case "DRAGVS":
                    handle = DwgRecord.Hex(Value(name, "0"));
                    break;
                case "CPSNID":
                    handle = DwgRecord.Hex(Value("CEPSNID", Value("CPSNID", "0")));
                    break;
                case "_VPORTENTITIES":
                    handle = _viewportHeaders;
                    break;
                case "_BLOCKS":
                    handle = _drawing.Table("BLOCK_RECORD")?.Handle ?? 0;
                    break;
                case "_LAYERS":
                    handle = _drawing.Table("LAYER")?.Handle ?? 0;
                    break;
                case "_STYLES":
                    handle = _drawing.Table("STYLE")?.Handle ?? 0;
                    break;
                case "_LTYPES":
                    handle = _drawing.Table("LTYPE")?.Handle ?? 0;
                    break;
                case "_VIEWS":
                    handle = _drawing.Table("VIEW")?.Handle ?? 0;
                    break;
                case "_UCSS":
                    handle = _drawing.Table("UCS")?.Handle ?? 0;
                    break;
                case "_VPORTS":
                    handle = _drawing.Table("VPORT")?.Handle ?? 0;
                    break;
                case "_APPIDS":
                    handle = _drawing.Table("APPID")?.Handle ?? 0;
                    break;
                case "_DIMSTYLES":
                    handle = _drawing.Table("DIMSTYLE")?.Handle ?? 0;
                    break;
                case "_NAMEDOBJECTS":
                    handle = Root()?.Handle ?? 0;
                    break;
                case "_GROUPS":
                    handle = Entry(null, "ACAD_GROUP");
                    break;
                case "_MLINESTYLES":
                    handle = Entry(null, "ACAD_MLINESTYLE");
                    break;
                case "_LAYOUTS":
                    handle = Entry(null, "ACAD_LAYOUT");
                    break;
                case "_PLOTSETTINGS":
                    handle = Entry(null, "ACAD_PLOTSETTINGS");
                    break;
                case "_PLOTSTYLES":
                    handle = Entry(null, "ACAD_PLOTSTYLENAME");
                    break;
                case "_MATERIALS":
                    handle = Entry(null, "ACAD_MATERIAL");
                    break;
                case "_COLORS":
                    handle = Entry(null, "ACAD_COLOR");
                    break;
                case "_VISUALSTYLES":
                    handle = Entry(null, "ACAD_VISUALSTYLE");
                    break;
                case "_PAPERSPACE":
                    handle = _drawing.HandleOf("BLOCK_RECORD", "*Paper_Space");
                    break;
                case "_MODELSPACE":
                    handle = _drawing.HandleOf("BLOCK_RECORD", "*Model_Space");
                    break;
                case "_BYLAYER":
                    handle = _drawing.HandleOf("LTYPE", "ByLayer");
                    break;
                case "_BYBLOCK":
                    handle = _drawing.HandleOf("LTYPE", "ByBlock");
                    break;
                case "_CONTINUOUS":
                    handle = _drawing.HandleOf("LTYPE", "Continuous");
                    break;
            }

            return handle != 0 && _written.Contains(handle) ? handle : 0;
        }

        /// <summary>The root dictionary: the first DICTIONARY of the objects that no object owns.</summary>
        private DwgRecord Root() => Root(_drawing);

        /// <summary>The root dictionary of <paramref name="drawing"/>: the first DICTIONARY of its objects that no object owns.</summary>
        internal static DwgRecord Root(DwgDrawing drawing)
        {
            return drawing.Objects.Find(record => record.Type == "DICTIONARY" && record.Owner == 0);
        }

        /// <summary>The handle of the entry <paramref name="name"/> of the dictionary that the root names <paramref name="dictionary"/>, or of the root itself where that is null.</summary>
        private ulong Entry(string dictionary, string name)
        {
            DwgRecord holder = Root();

            if (holder != null && dictionary != null)
            {
                holder = _drawing.Find(EntryOf(holder, dictionary));
            }

            return holder == null ? 0 : EntryOf(holder, name);
        }

        internal static ulong EntryOf(DwgRecord dictionary, string name)
        {
            string key = null;

            foreach (KeyValuePair<int, string> group in dictionary.Body)
            {
                if (group.Key == 3)
                {
                    key = group.Value;
                }
                else if ((group.Key == 350 || group.Key == 360) && key != null)
                {
                    if (string.Equals(key.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return DwgRecord.Hex(group.Value);
                    }

                    key = null;
                }
            }

            return 0;
        }
    }
}
