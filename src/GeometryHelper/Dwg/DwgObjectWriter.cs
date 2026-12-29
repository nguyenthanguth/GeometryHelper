using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// Encodes the records of a DXF file into the objects of a DWG file, the reverse of <see cref="DwgObjectReader"/> and
    /// the transcoder: each record's groups are put back into the fields of its object in the order of the file, its
    /// handles into the handle stream, its texts from R2007 into the string stream. An object is its size, from R2010 the
    /// size of its handles, its data and its check sum. The field orders follow the Open Design Specification for .dwg
    /// files and the writer of ACadSharp (MIT), whose notice stands in THIRD-PARTY-NOTICES.md; each is the mirror of the
    /// reader's, which the round trip of the tests holds them to.
    /// </summary>
    internal sealed partial class DwgObjectWriter
    {
        private readonly DwgDrawing _drawing;
        private readonly int _version;
        private readonly Dictionary<string, int> _classes = new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly HashSet<ulong> _written;
        private readonly ulong _modelSpace;
        private readonly ulong _paperSpace;
        private DwgBitWriter _data;
        private DwgBitWriter _strings;
        private DwgBitWriter _handles;
        private DwgRecord _record;
        private Dictionary<ulong, DwgRecord> _leaders;
        private Dictionary<string, List<ulong>> _inserts;
        private Dictionary<ulong, KeyValuePair<ulong, ulong>> _links;

        /// <summary>The type of the record that stands for the table of viewport entity headers of a file of R2000.</summary>
        public const string ViewportHeaderControl = "VP_ENT_HDR_CTRL";

        /// <summary>The type of the record that stands for one entry of that table: the header of a viewport.</summary>
        public const string ViewportHeader = "VP_ENT_HDR";

        /// <summary>
        /// For a file of R2000, the handle of the header of each viewport (the handle of the viewport to that of its header),
        /// which the file writer sets: AutoCAD keeps one for each viewport it has numbered and the viewport names it.
        /// </summary>
        public Dictionary<ulong, ulong> ViewportHeaders { get; } = new Dictionary<ulong, ulong>();

        /// <summary>
        /// For a file before R2010, the CELLSTYLEMAP the file writer made for a table style that has none (the handle of the map
        /// to the style): its cell styles are the style's three rows.
        /// </summary>
        public Dictionary<ulong, DwgRecord> CellStyleMapStyles { get; } = new Dictionary<ulong, DwgRecord>();

        /// <summary>
        /// An encoder of the records of <paramref name="drawing"/> into objects of <paramref name="version"/> (such as 1032),
        /// whose types of 500 and up are numbered by <paramref name="classes"/> (the DXF names in their order), and which
        /// writes the handles of <paramref name="written"/> alone, 0 for any other.
        /// </summary>
        public DwgObjectWriter(DwgDrawing drawing, int version, IList<string> classes, HashSet<ulong> written)
        {
            _drawing = drawing;
            _version = version;
            _written = written;

            for (int i = 0; i < classes.Count; i++)
            {
                if (!_classes.ContainsKey(classes[i]))
                {
                    _classes[classes[i]] = 500 + i;
                }
            }

            _modelSpace = drawing.HandleOf("BLOCK_RECORD", "*Model_Space");
            _paperSpace = drawing.HandleOf("BLOCK_RECORD", "*Paper_Space");
        }

        private bool R2004Plus => _version >= 1018;

        private bool? _holdsRoundTripOf2007;

        /// <summary>
        /// Whether the drawing holds the extended records AutoCAD keeps what a form older than R2010 has no place for in: the
        /// vertex identifiers of a polyline (the XRECORD whose first group is <c>VERTEXIDENTIFIER</c>) and, in R2007, the mark
        /// of a dimension of the constraints (<c>ISDYNAMIC</c>), which the constraint groups of a block need there: a file of
        /// R2007 or before has no identifier in a LWPOLYLINE, and AUDIT finds an error in each group whose polylines have no
        /// identifiers. A drawing made into such a version by <see cref="Dxf.DxfVersionConverter"/> holds them, and one whose
        /// constraints are on no polyline needs none. One that needs them and holds none, such as the text of R2010 given to
        /// the writer as it is, has the constraint groups of its blocks left out; those of model or paper space are written
        /// all the same.
        /// </summary>
        private bool HoldsRoundTripOf2007
        {
            get
            {
                if (_holdsRoundTripOf2007 == null)
                {
                    _holdsRoundTripOf2007 =
                        _drawing.Objects.Exists(r =>
                            r.Type == "XRECORD"
                            && r.Body.Exists(g =>
                                g.Key == 102 && (g.Value.Trim() == "VERTEXIDENTIFIER" || g.Value.Trim() == "ISDYNAMIC")
                            )
                        )
                        || !_drawing.Objects.Exists(r =>
                            r.Type == "ACDBASSOCGEOMDEPENDENCY"
                            && r.Body.Exists(g =>
                                g.Key == 330 && _drawing.Find(DwgRecord.Hex(g.Value))?.Type == "LWPOLYLINE"
                            )
                        );
                }

                return _holdsRoundTripOf2007.Value;
            }
        }

        private bool R2007Plus => _version >= 1021;

        private bool R2010Plus => _version >= 1024;

        private bool R2013Plus => _version >= 1027;

        private bool R2018Plus => _version >= 1032;

        /// <summary>The index a DWG stores for a lineweight in hundredths of a millimetre: 29 by layer, 30 by block, 31 the default.</summary>
        public static int LineWeightIndex(int lineWeight)
        {
            switch (lineWeight)
            {
                case -2:
                    return 30;
                case -3:
                    return 31;
            }

            int index = Array.IndexOf(DwgObjectReader.LineWeights, lineWeight);
            return index >= 0 ? index : 29;
        }

        /// <summary>
        /// The type number of <paramref name="record"/> in the file, a fixed number or that of its class; -1 where its
        /// type is not written yet.
        /// </summary>
        public int TypeOf(DwgRecord record)
        {
            string type = record.Type;

            if (type.StartsWith("TABLE:", StringComparison.Ordinal))
            {
                switch (type.Substring(6))
                {
                    case "BLOCK_RECORD":
                        return 0x30;
                    case "LAYER":
                        return 0x32;
                    case "STYLE":
                        return 0x34;
                    case "LTYPE":
                        return 0x38;
                    case "VIEW":
                        return 0x3C;
                    case "UCS":
                        return 0x3E;
                    case "VPORT":
                        return 0x40;
                    case "APPID":
                        return 0x42;
                    case "DIMSTYLE":
                        return 0x44;
                    default:
                        return -1;
                }
            }

            // The two kinds of object a file of R2000 holds for its viewports, made by the file writer (see ViewportHeaders).
            if (type == ViewportHeaderControl)
            {
                return 0x46;
            }

            if (type == ViewportHeader)
            {
                return 0x47;
            }

            if (record.Raw != null)
            {
                return record.Raw.IsWrittenIn(_version) && _classes.TryGetValue(type, out int kept) ? kept : -1;
            }

            if (_classes.TryGetValue(type, out int number) && Encoder(type) != null)
            {
                return
                    (type == "VISUALSTYLE" && !R2013Plus && IsListedVisualStyle(record))
                    || (
                        type == "ACDBASSOC2DCONSTRAINTGROUP"
                        && (
                            !NodesAreKnown(record)
                            || !NodesRead(record)
                            || (!R2010Plus && !HoldsRoundTripOf2007 && !_drawing.IsOfALayout(record))
                        )
                    )
                    || (type.EndsWith("DEPENDENCY", StringComparison.Ordinal) && !DependentPathIsKnown(record))
                    || (type == "ACDBASSOCEDGEACTIONPARAM" && !EdgeCurvesAreKnown(record))
                    || (type == "ACDBASSOCGEOMDEPENDENCY" && R2013Plus && !EdgeNameIsKnown(record))
                    || (IsSurface(type) && (!HasAcisData(record) || !SurfaceDataIsWritable(record)))
                    || (type == "ACSH_BREP_CLASS" && ShBody(record) == null)
                    // A HELIX without its spline or what it was made from is left out: AutoCAD 2021 opens no drawing
                    // that holds one.
                    || (
                        type == "HELIX"
                        && (record.Of("AcDbSpline").Each(10).Count == 0 || record.Of("AcDbHelix").Each(10).Count == 0)
                    )
                    || (IsHistoryNode(type) && !ShCurvesAreWritable(record))
                    ? -1
                    : number;
            }

            switch (type)
            {
                case "TEXT":
                    return 0x01;
                case "ATTRIB":
                    return Embedded(record) && !R2018Plus ? -1 : 0x02;
                case "ATTDEF":
                    return Embedded(record) && !R2018Plus ? -1 : 0x03;
                case "BLOCK":
                    return 0x04;
                case "ENDBLK":
                    return 0x05;
                case "SEQEND":
                    return 0x06;
                case "INSERT":
                    return record.Body.Exists(g => g.Key == 100 && g.Value.Trim() == "AcDbMInsertBlock") ? 0x08 : 0x07;
                case "VERTEX":
                    return VertexType(record);
                case "POLYLINE":
                    return PolylineType(record);
                case "DIMENSION":
                    return DimensionType(record);
                case "ARC":
                    return 0x11;
                case "CIRCLE":
                    return 0x12;
                case "LINE":
                    return 0x13;
                case "POINT":
                    return 0x1B;
                case "3DFACE":
                    return 0x1C;
                case "SOLID":
                    return 0x1F;
                case "TRACE":
                    return 0x20;
                case "SHAPE":
                    return ShapeNumber(record) > 0 && ShapeStyle() != 0 ? 0x21 : -1;
                case "VIEWPORT":
                    return 0x22;
                case "REGION":
                    return HasAcisData(record) ? 0x25 : -1;
                case "3DSOLID":
                    return HasAcisData(record) ? 0x26 : -1;
                case "BODY":
                    return HasAcisData(record) ? 0x27 : -1;
                case "LEADER":
                    return 0x2D;
                case "TOLERANCE":
                    return 0x2E;
                case "OLE2FRAME":
                    return 0x4A;
                case "MLINE":
                    return 0x2F;
                case "HATCH":
                    return 0x4E;
                case "ELLIPSE":
                    return 0x23;
                case "SPLINE":
                    return 0x24;
                case "RAY":
                    return 0x28;
                case "XLINE":
                    return 0x29;
                case "DICTIONARY":
                    return 0x2A;
                case "MTEXT":
                    return 0x2C;
                case "BLOCK_RECORD":
                    return 0x31;
                case "LAYER":
                    return 0x33;
                case "STYLE":
                    return 0x35;
                case "LTYPE":
                    return 0x39;
                case "VIEW":
                    return 0x3D;
                case "UCS":
                    return 0x3F;
                case "VPORT":
                    return 0x41;
                case "APPID":
                    return 0x43;
                case "DIMSTYLE":
                    return 0x45;
                case "GROUP":
                    return 0x48;
                case "MLINESTYLE":
                    return 0x49;
                case "LWPOLYLINE":
                    return 0x4D;
                case "XRECORD":
                    return 0x4F;
                case "ACDBPLACEHOLDER":
                    return 0x50;
                case "LAYOUT":
                    return 0x52;
                default:
                    return -1;
            }
        }

        private static int VertexType(DwgRecord record)
        {
            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key != 100)
                {
                    continue;
                }

                switch (group.Value.Trim())
                {
                    case "AcDb2dVertex":
                        return 0x0A;
                    case "AcDb3dPolylineVertex":
                        return 0x0B;
                    case "AcDbPolygonMeshVertex":
                        return 0x0C;
                    case "AcDbPolyFaceMeshVertex":
                        return 0x0D;
                    case "AcDbFaceRecord":
                        return 0x0E;
                }
            }

            return 0x0A;
        }

        /// <summary>Whether an attribute is one of several lines, which holds an MTEXT of its own, written from R2018.</summary>
        private static bool Embedded(DwgRecord record) => record.Body.Exists(g => g.Key == 101);

        private static int DimensionType(DwgRecord record)
        {
            // A dimension of R12 carries no subclass markers: the low bits of its 70 say what it is.
            if (!record.Body.Exists(g => g.Key == 100))
            {
                switch (record.Of(null).Int(70) & 7)
                {
                    case 0:
                        return 0x15;
                    case 1:
                        return 0x16;
                    case 2:
                        return 0x18;
                    case 3:
                        return 0x1A;
                    case 4:
                        return 0x19;
                    case 5:
                        return 0x17;
                    case 6:
                        return 0x14;
                    default:
                        return -1;
                }
            }

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key != 100)
                {
                    continue;
                }

                switch (group.Value.Trim())
                {
                    case "AcDbOrdinateDimension":
                        return 0x14;
                    case "AcDbRotatedDimension":
                        return 0x15;
                    case "AcDb3PointAngularDimension":
                        return 0x17;
                    case "AcDb2LineAngularDimension":
                        return 0x18;
                    case "AcDbRadialDimension":
                        return 0x19;
                    case "AcDbDiametricDimension":
                        return 0x1A;
                }
            }

            return record.Body.Exists(g => g.Key == 100 && g.Value.Trim() == "AcDbAlignedDimension") ? 0x16 : -1;
        }

        private static int PolylineType(DwgRecord record)
        {
            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key != 100)
                {
                    continue;
                }

                switch (group.Value.Trim())
                {
                    case "AcDb2dPolyline":
                        return 0x0F;
                    case "AcDb3dPolyline":
                        return 0x10;
                    case "AcDbPolyFaceMesh":
                        return 0x1D;
                    case "AcDbPolygonMesh":
                        return 0x1E;
                }
            }

            return 0x0F;
        }

        /// <summary>The encoder of the data of a type by its DXF name, for the types written by class; null for one that is not.</summary>
        private Action Encoder(string type)
        {
            switch (type)
            {
                case "ACDBDICTIONARYWDFLT":
                    return () => WriteDictionary(true);
                case "DICTIONARYVAR":
                    return WriteDictionaryVariable;
                case "SCALE":
                    return WriteScale;
                case "ACDBPLACEHOLDER":
                    return () => { };
                case "SURFACE":
                case "PLANESURFACE":
                case "NURBSURFACE":
                case "EXTRUDEDSURFACE":
                case "REVOLVEDSURFACE":
                case "LOFTEDSURFACE":
                case "SWEPTSURFACE":
                    return WriteSurface;
                case "LAYOUT":
                    return WriteLayout;
                case "PLOTSETTINGS":
                    return WritePlotSettings;
                case "XRECORD":
                    return WriteXRecord;
                case "LWPOLYLINE":
                    return WriteLwPolyline;
                case "DBCOLOR":
                    return WriteBookColour;
                case "IMAGE":
                    return () => WriteRasterImage("AcDbRasterImage");
                case "WIPEOUT":
                    return () => WriteRasterImage("AcDbWipeout");
                case "IMAGEDEF":
                    return WriteImageDefinition;
                case "PDFUNDERLAY":
                case "DWFUNDERLAY":
                case "DGNUNDERLAY":
                    return WritePdfUnderlay;
                case "DWFDEFINITION":
                case "DGNDEFINITION":
                case "PDFDEFINITION":
                    return WritePdfDefinition;
                case "RASTERVARIABLES":
                    return WriteRasterVariables;
                case "SPATIAL_FILTER":
                    return WriteSpatialFilter;
                case "LAYER_FILTER":
                    return WriteLayerFilter;
                case "WIPEOUTVARIABLES":
                    return () => _data.BitShort(_record.Of("AcDbWipeoutVariables").Int(70, 1));
                case "ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION":
                    return WriteDynamicBlockPurgePreventer;
                case "ACAD_EVALUATION_GRAPH":
                    return WriteEvaluationGraph;
                case "ACSH_HISTORY_CLASS":
                    return WriteShHistory;
                case "ACSH_BOX_CLASS":
                case "ACSH_WEDGE_CLASS":
                    return () => WriteShLengths(3);
                case "ACSH_CYLINDER_CLASS":
                case "ACSH_CONE_CLASS":
                    return () => WriteShLengths(4);
                case "ACSH_SPHERE_CLASS":
                    return () => WriteShLengths(1);
                case "ACSH_TORUS_CLASS":
                    return () => WriteShLengths(2);
                case "ACSH_PYRAMID_CLASS":
                    return WriteShPyramid;
                case "ACSH_BOOLEAN_CLASS":
                    return WriteShBoolean;
                case "ACSH_FILLET_CLASS":
                    return WriteShFillet;
                case "ACSH_CHAMFER_CLASS":
                    return WriteShChamfer;
                case "ACSH_EXTRUSION_CLASS":
                case "ACSH_SWEEP_CLASS":
                    return WriteShSweep;
                case "ACSH_REVOLVE_CLASS":
                    return WriteShRevolve;
                case "ACSH_LOFT_CLASS":
                    return WriteShLoft;
                case "ACSH_BREP_CLASS":
                    return WriteShBrep;
                case "BLOCKGRIPLOCATIONCOMPONENT":
                    return WriteBlockGripLocationComponent;
                case "BLOCKLINEARGRIP":
                    return WriteBlockLinearGrip;
                case "BLOCKLINEARPARAMETER":
                    return WriteBlockLinearParameter;
                case "BLOCKSTRETCHACTION":
                    return WriteBlockStretchAction;
                case "BLOCKVISIBILITYPARAMETER":
                    return WriteBlockVisibilityParameter;
                case "BLOCKVISIBILITYGRIP":
                case "BLOCKROTATIONGRIP":
                case "BLOCKXYGRIP":
                case "BLOCKPOLARGRIP":
                case "BLOCKLOOKUPGRIP":
                    return WritePlainGrip;
                case "BLOCKFLIPPARAMETER":
                    return WriteBlockFlipParameter;
                case "BLOCKFLIPGRIP":
                    return WriteBlockFlipGrip;
                case "BLOCKFLIPACTION":
                    return WriteBlockFlipAction;
                case "BLOCKROTATIONPARAMETER":
                    return WriteBlockRotationParameter;
                case "BLOCKROTATEACTION":
                    return WriteBlockRotateAction;
                case "BLOCKXYPARAMETER":
                    return WriteBlockXYParameter;
                case "BLOCKPOLARPARAMETER":
                    return WriteBlockPolarParameter;
                case "BLOCKPOLARSTRETCHACTION":
                    return WriteBlockPolarStretchAction;
                case "BLOCKMOVEACTION":
                    return WriteBlockMoveAction;
                case "BLOCKSCALEACTION":
                    return WriteBlockScaleAction;
                case "BLOCKARRAYACTION":
                    return WriteBlockArrayAction;
                case "BLOCKLOOKUPPARAMETER":
                    return WriteBlockLookupParameter;
                case "BLOCKLOOKUPACTION":
                    return WriteBlockLookupAction;
                case "BLOCKALIGNMENTPARAMETER":
                    return WriteBlockAlignmentParameter;
                case "BLOCKALIGNMENTGRIP":
                    return WriteBlockLinearGrip;
                case "BLOCKPOINTPARAMETER":
                    return WriteBlockPointParameter;
                case "BLOCKBASEPOINTPARAMETER":
                    return WriteBlockBasePointParameter;
                case "ACDB_DYNAMICBLOCKPROXYNODE":
                    return WriteDynamicBlockProxyNode;
                case "BLOCKUSERPARAMETER":
                    return WriteBlockUserParameter;
                case "BLOCKPROPERTIESTABLE":
                    return WriteBlockPropertiesTable;
                case "BLOCKPROPERTIESTABLEGRIP":
                    return WritePlainGrip;
                case "ACDB_BLOCKREPRESENTATION_DATA":
                    return WriteBlockRepresentationData;
                case "ACAD_TABLE":
                    return R2010Plus ? WriteTable : WriteTableBefore2010;
                case "TABLESTYLE":
                    return R2010Plus ? WriteTableStyle : WriteTableStyleOfR2007;
                case "CELLSTYLEMAP":
                    return R2010Plus ? (Action)null : WriteCellStyleMap;
                case "TABLECONTENT":
                    return WriteTableContentObject;
                case "TABLEGEOMETRY":
                    return WriteTableGeometry;
                case "DATATABLE":
                case "ACDBDATATABLE":
                    return R2007Plus ? (Action)null : WriteDataTable;
                case "HELIX":
                    return WriteHelix;
                case "MULTILEADER":
                    return WriteMultiLeader;
                case "MLEADERSTYLE":
                    return WriteMultiLeaderStyle;
                case "IMAGEDEF_REACTOR":
                    return () => _data.BitLong(_record.Of("AcDbRasterImageDefReactor").Int(90, 2));
                case "MATERIAL":
                    return WriteMaterial;
                case "VISUALSTYLE":
                    return WriteVisualStyle;
                case "ACDBDETAILVIEWSTYLE":
                    return WriteDetailViewStyle;
                case "ACDBSECTIONVIEWSTYLE":
                    return WriteSectionViewStyle;
                case "SORTENTSTABLE":
                    return WriteSortEntitiesTable;
                case "FIELDLIST":
                    return WriteFieldList;
                case "FIELD":
                    return WriteField;
                case "DATALINK":
                    return WriteDataLink;
                case "ACDBASSOCPERSSUBENTMANAGER":
                    return WriteAssocPersSubentManager;
                case "ACDBPERSSUBENTMANAGER":
                    return WritePersSubentManager;
                case "ACDBASSOCVARIABLE":
                    return WriteAssocVariable;
                case "ACDBASSOCNETWORK":
                    return WriteAssocNetwork;
                case "ACDBASSOCACTION":
                    return WriteAssocActionObject;
                case "ACDBASSOCARRAYACTIONBODY":
                case "ACDBASSOCARRAYMODIFYACTIONBODY":
                    return WriteAssocArrayActionBody;
                case "AcDbCenterMarkActionBody":
                case "AcDbCenterLineActionBody":
                    return WriteAssocSmartCenterActionBody;
                case "ACDBASSOCVERTEXACTIONPARAM":
                    return WriteAssocVertexActionParam;
                case "ACDBASSOCEDGEACTIONPARAM":
                    return WriteAssocEdgeActionParam;
                case "ACDBASSOC2DCONSTRAINTGROUP":
                    return WriteAssocConstraintGroup;
                case "ACDBASSOCDEPENDENCY":
                    return WriteAssocDependency;
                case "ACDBASSOCGEOMDEPENDENCY":
                    return WriteAssocGeomDependency;
                case "ACDBASSOCVALUEDEPENDENCY":
                    return WriteAssocValueDependency;
                case "ASSOCDIMDEPENDENCYBODY":
                case "BLOCKPARAMDEPENDENCYBODY":
                    return WriteAssocDependencyBody;
                case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                case "BLOCKVERTICALCONSTRAINTPARAMETER":
                case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    return WriteBlockConstraintParameter;
                case "BREAKDATA":
                    return WriteBreakData;
                case "ACDB_TEXTOBJECTCONTEXTDATA_CLASS":
                    return WriteTextObjectContextData;
                case "ACDB_MTEXTOBJECTCONTEXTDATA_CLASS":
                    return WriteMTextObjectContextData;
                case "ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS":
                    return WriteMTextAttributeObjectContextData;
                case "ACDB_BLKREFOBJECTCONTEXTDATA_CLASS":
                    return WriteBlockReferenceObjectContextData;
                case "ACDB_HATCHSCALECONTEXTDATA_CLASS":
                    return WriteHatchScaleObjectContextData;
                case "ACDB_HATCHVIEWCONTEXTDATA_CLASS":
                    return WriteHatchViewObjectContextData;
                case "ACDB_MLEADEROBJECTCONTEXTDATA_CLASS":
                    return WriteMLeaderObjectContextData;
                case "ACDB_LEADEROBJECTCONTEXTDATA_CLASS":
                    return WriteLeaderObjectContextData;
                case "ACDB_FCFOBJECTCONTEXTDATA_CLASS":
                    return WriteFcfObjectContextData;
                case "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS":
                    return WriteAlignedDimensionObjectContextData;
                case "ACDB_RADIMOBJECTCONTEXTDATA_CLASS":
                    return WriteRadialDimensionObjectContextData;
                case "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS":
                    return WriteDiametricDimensionObjectContextData;
                case "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS":
                    return WriteAngularDimensionObjectContextData;
                case "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS":
                    return WriteOrdinateDimensionObjectContextData;
                case "ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS":
                    return WriteRadialDimensionLargeObjectContextData;
                case "ARC_DIMENSION":
                    return WriteArcDimension;
                case "LARGE_RADIAL_DIMENSION":
                    return WriteLargeRadialDimension;
                case "DIMASSOC":
                    return WriteDimAssoc;
                default:
                    return null;
            }
        }

        /// <summary>
        /// The bytes of the object of <paramref name="record"/>: its size as a modular short, from R2010 the size of its
        /// handles as a modular char, its data and its check sum. Null where its type is not written yet.
        /// </summary>
        public byte[] Write(DwgRecord record)
        {
            int type = TypeOf(record);

            if (type < 0)
            {
                return null;
            }

            _record = record;
            _data = new DwgBitWriter();
            _strings = new DwgBitWriter();
            _handles = new DwgBitWriter();

            if (R2010Plus)
            {
                _data.ObjectType(type);
            }
            else
            {
                _data.BitShort(type);

                // The size of the data in bits, before the handles: written when the object is done.
                _data.RawLong(0);
            }

            _data.Handle(0, record.Handle);

            if (record.Raw != null)
            {
                WriteExtendedData(record.Raw);
            }
            else
            {
                WriteExtendedData();
            }

            // An object of a class says whether it is an entity by group 281 in CLASSES; a fixed type says it by its number.
            bool entity = IsEntity(type, record);

            if (entity && record.Raw != null)
            {
                WriteRawEntityCommon(record.Raw);
            }
            else if (entity)
            {
                WriteEntityCommon();
            }
            else
            {
                _data.BitLong(Written(record.Reactors).Count);

                if (R2004Plus)
                {
                    _data.Bit(!_written.Contains(record.XDictionary));
                }

                if (R2013Plus)
                {
                    _data.Bit(false);
                }

                Owner(record.Owner);
                WriteReactors();
            }

            if (record.Raw != null)
            {
                WriteRaw(record.Raw);
            }
            else
            {
                WriteBody(type);
            }

            return Finish();
        }

        // The extended data of an object kept as it was read, block by block; one of an application that is not written is left out.
        private void WriteExtendedData(DwgRawObject raw)
        {
            if (raw.ExtendedData != null)
            {
                foreach (KeyValuePair<ulong, byte[]> block in raw.ExtendedData)
                {
                    if (_written.Contains(block.Key))
                    {
                        _data.BitShort(block.Value.Length);
                        _data.Handle(5, block.Key);
                        _data.Bytes(block.Value);
                    }
                }
            }

            _data.BitShort(0);
        }

        // The data, the texts and the handles of the class, bit for bit.
        private void WriteRaw(DwgRawObject raw)
        {
            _data.Append(raw.Bytes, raw.DataAt, raw.DataBits);
            _strings.Append(raw.Bytes, raw.StringsAt, raw.StringBits);
            _handles.Append(raw.Bytes, raw.HandlesAt, raw.HandleBits);
        }

        private bool IsEntity(int type, DwgRecord record)
        {
            if (type < 500)
            {
                return IsEntity(type);
            }

            int index = type - 500;

            if (
                index < _drawing.Classes.Count
                && string.Equals(
                    _drawing.Classes[index].Of(null).Text(1).Trim(),
                    record.Type,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return _drawing.Classes[index].Of(null).Int(281) != 0;
            }

            return record.Body.Exists(g => g.Key == 100 && g.Value.Trim() == "AcDbEntity");
        }

        private static bool IsEntity(int type) =>
            type < 0x2A || (type >= 0x2B && type <= 0x2F) || type == 0x4A || type == 0x4D || type == 0x4E;

        /// <summary>The data, the strings and the handles put together, with the sizes and the check sum around them.</summary>
        private byte[] Finish()
        {
            var body = new DwgBitWriter();
            body.Append(_data);

            if (R2007Plus)
            {
                long size = _strings.Position;

                if (size > 0)
                {
                    body.Append(_strings);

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
            }

            long handlesAt = body.Position;
            body.Append(_handles);
            body.PadToByte(true);
            byte[] bytes = body.ToArray();

            if (!R2010Plus)
            {
                // The raw long after the type: the bits of the data, from the start of the object, before the handles.
                var size = new DwgBitWriter();
                size.RawLong((int)handlesAt);
                byte[] value = size.ToArray();
                int typeBits = 0;
                var probe = new DwgBitReader(bytes);
                probe.BitShort();
                typeBits = (int)probe.Position;
                var patched = new DwgBitWriter();
                var reader = new DwgBitReader(bytes);
                patched.Bits(reader.Bits(typeBits), typeBits);
                reader.Bits(32);
                patched.Bytes(value);

                while (reader.Remaining > 0)
                {
                    patched.Bit(reader.Bit());
                }

                bytes = patched.ToArray();
            }

            var output = new DwgBitWriter();
            output.ModularShort(bytes.Length);

            if (R2010Plus)
            {
                output.ModularChar((bytes.Length * 8L) - handlesAt, false);
            }

            output.Bytes(bytes);
            byte[] head = output.ToArray();
            int crc = DwgCrc.Of(head, 0, head.Length, DwgCrc.Seed);
            var result = new byte[head.Length + 2];
            Array.Copy(head, result, head.Length);
            result[head.Length] = (byte)crc;
            result[head.Length + 1] = (byte)(crc >> 8);
            return result;
        }

        /// <summary>A handle in the handle stream, of <paramref name="code"/>; 0 where the object it names is not written.</summary>
        private void H(int code, ulong handle)
        {
            _handles.Handle(code, handle != 0 && _written.Contains(handle) ? handle : 0);
        }

        /// <summary>
        /// The owner, as AutoCAD writes it: by its step from the object's own handle where that is one or the smaller number
        /// to write (codes 6 and 8 for one after and one before, 0xA and 0xC for more), else as itself (code 4): the owner of
        /// the block record that follows its table is written 8, one before, though its own handle 1 is as short.
        /// </summary>
        private void Owner(ulong owner)
        {
            ulong own = _record.Handle;

            if (owner == 0 || !_written.Contains(owner))
            {
                _handles.Handle(4, 0);
                return;
            }

            ulong step = owner > own ? owner - own : own - owner;

            if (step == 1 || step < owner)
            {
                _handles.RelativeHandle(own, owner);
            }
            else
            {
                _handles.Handle(4, owner);
            }
        }

        private List<ulong> Written(List<ulong> handles)
        {
            return handles.FindAll(handle => _written.Contains(handle));
        }

        private void WriteReactors()
        {
            foreach (ulong reactor in Written(_record.Reactors))
            {
                H(4, reactor);
            }

            if (!R2004Plus || _written.Contains(_record.XDictionary))
            {
                H(3, _record.XDictionary);
            }
        }

        /// <summary>A text of the object: before R2007 in the data in the drawing's code page, from R2007 in the string stream as UTF-16.</summary>
        private void T(string text)
        {
            text = text ?? string.Empty;

            if (R2007Plus)
            {
                _strings.TextUnicode(text);
            }
            else
            {
                _data.Text(_drawing.PageBytes(text));
            }
        }

        /// <summary>
        /// Whether the application at <paramref name="start"/> is the stamp <c>AcDbSavedByObjectVersion</c> of ACAD on a visual
        /// style of R2013 or before that is written as R2018: AutoCAD brings the style up to its own version and keeps no stamp.
        /// </summary>
        private bool IsVersionStampOfConvertedStyle(List<KeyValuePair<int, string>> groups, int start) =>
            start + 1 < groups.Count
            && groups[start].Value.Trim() == "ACAD"
            && groups[start + 1].Value.Trim() == "AcDbSavedByObjectVersion"
            && R2018Plus
            && _record.Type == "VISUALSTYLE"
            && !IsListedVisualStyle(_record);

        /// <summary>
        /// The extended data: for each application its size in bytes, the handle of its APPID and its values, each a byte of
        /// its DXF group less 1000 and the value; then a size of 0. An application has one block: AutoCAD 2021 refuses a DWG
        /// with two (ErrorStatus=53), while of a DXF with two it takes the last, after the others, so that is what is written; a
        /// copy too long to be written takes the place of none. Of a HATCH the first is written instead: OpenCAD2D 3.0.0 to
        /// 4.1.0 gave hatches their data twice and an edit there changed the first copy alone, so that one holds what the user
        /// last set.
        /// </summary>
        private void WriteExtendedData()
        {
            List<KeyValuePair<int, string>> groups = _record.XData;

            // A visual style AutoCAD saves before R2018, and an extruded or swept surface before R2007, carries the stamp of the
            // version it was saved by (0): without it AutoCAD 2021 refuses a file of R2000 or R2004 with such a surface brought down
            // from R2010.
            if (
                (
                    _record.Type == "VISUALSTYLE"
                    || (!R2007Plus && (_record.Type == "EXTRUDEDSURFACE" || _record.Type == "SWEPTSURFACE"))
                )
                && !R2018Plus
                && !groups.Exists(g => g.Key == 1000 && g.Value.Trim() == "AcDbSavedByObjectVersion")
            )
            {
                groups = new List<KeyValuePair<int, string>>(groups)
                {
                    new KeyValuePair<int, string>(1001, "ACAD"),
                    new KeyValuePair<int, string>(1000, "AcDbSavedByObjectVersion"),
                    new KeyValuePair<int, string>(1070, "0"),
                };
            }

            // From R2010 the sub-units of a dimension style are fields of its own, and leave its data.
            if (_record.Type == "DIMSTYLE" && _version >= 1024)
            {
                groups = WithoutSubUnits(groups);
            }

            RoundTripColour kept = R2004Plus ? RoundTripColourOf(_record) : null;

            if (kept != null)
            {
                // The colour went into the record's own, as AutoCAD does when it saves such a drawing as R2004 or later; the
                // application ACAD goes if nothing else is left of its data.
                groups = new List<KeyValuePair<int, string>>(groups);
                groups.RemoveRange(kept.At, kept.Count);

                if (kept.At >= groups.Count || groups[kept.At].Key == 1001)
                {
                    groups.RemoveAt(kept.At - 1);
                }
            }

            int material = R2007Plus ? RoundTripMaterialAt(groups) : -1;

            if (material >= 0)
            {
                // The material went into the entity's own, as AutoCAD takes it when it reads an R2004 file.
                groups = new List<KeyValuePair<int, string>>(groups);
                groups.RemoveRange(material, 2);

                if (material >= groups.Count || groups[material].Key == 1001)
                {
                    groups.RemoveAt(material - 1);
                }
            }

            var blocks = new List<KeyValuePair<ulong, byte[]>>();
            int i = 0;

            while (i < groups.Count)
            {
                if (groups[i].Key != 1001)
                {
                    i++;
                    continue;
                }

                ulong application = _drawing.HandleOf("APPID", groups[i].Value);
                int start = i;
                var values = new System.IO.MemoryStream();

                for (i++; i < groups.Count && groups[i].Key != 1001; i++)
                {
                    WriteExtendedValue(values, groups, ref i);
                }

                if (
                    application == 0
                    || !_written.Contains(application)
                    || IsVersionStampOfConvertedStyle(groups, start)
                )
                {
                    continue;
                }

                byte[] written = values.ToArray();

                if (written.Length > short.MaxValue)
                {
                    WarnTruncated("extended data block size", written.Length, short.MaxValue);
                    continue;
                }

                if (_record.Type == "HATCH" && blocks.Exists(b => b.Key == application))
                {
                    continue;
                }

                blocks.RemoveAll(b => b.Key == application);
                blocks.Add(new KeyValuePair<ulong, byte[]>(application, written));
            }

            foreach (KeyValuePair<ulong, byte[]> block in blocks)
            {
                byte[] bytes = block.Value;

                if (bytes.Length == 0)
                {
                    continue;
                }

                _data.BitShort(bytes.Length);
                _data.Handle(5, block.Key);
                _data.Bytes(bytes);
            }

            _data.BitShort(0);
        }

        private void WriteExtendedValue(System.IO.Stream values, List<KeyValuePair<int, string>> groups, ref int i)
        {
            int code = groups[i].Key;
            string value = groups[i].Value;

            switch (code)
            {
                case 1000:
                    values.WriteByte(0);
                    string unescaped = DxfReader.Carets(value);

                    if (R2007Plus)
                    {
                        string text = unescaped;

                        if (text.Length > ushort.MaxValue)
                        {
                            WarnTruncated("extended data string length", text.Length, ushort.MaxValue);
                            text = text.Substring(0, ushort.MaxValue);
                        }

                        values.WriteByte((byte)text.Length);
                        values.WriteByte((byte)(text.Length >> 8));
                        byte[] utf16 = Encoding.Unicode.GetBytes(text);
                        values.Write(utf16, 0, utf16.Length);
                    }
                    else
                    {
                        // A length of two bytes, then the code page, one byte (30 for ANSI_1252), as AutoCAD writes it.
                        byte[] bytes = _drawing.PageBytes(unescaped);
                        int len = Math.Min(bytes.Length, ushort.MaxValue);

                        if (bytes.Length > ushort.MaxValue)
                        {
                            WarnTruncated("extended data string length", bytes.Length, ushort.MaxValue);
                        }

                        values.WriteByte((byte)len);
                        values.WriteByte((byte)(len >> 8));
                        values.WriteByte((byte)DwgFileWriter.CodePageNumber(_drawing.CodePage));
                        values.Write(bytes, 0, len);
                    }

                    break;
                case 1002:
                    values.WriteByte(2);
                    values.WriteByte((byte)(value.Trim() == "}" ? 1 : 0));
                    break;
                case 1003:
                    values.WriteByte(3);
                    BigEndian(values, _drawing.HandleOf("LAYER", value));
                    break;
                case 1004:
                    values.WriteByte(4);
                    byte[] chunk = Unhex(value);
                    int chunkLen = Math.Min(chunk.Length, 255);

                    if (chunk.Length > 255)
                    {
                        WarnTruncated("extended data binary chunk", chunk.Length, 255);
                    }

                    values.WriteByte((byte)chunkLen);
                    values.Write(chunk, 0, chunkLen);
                    break;
                case 1005:
                    values.WriteByte(5);
                    BigEndian(values, DwgRecord.Hex(value));
                    break;
                case 1010:
                case 1011:
                case 1012:
                case 1013:
                    values.WriteByte((byte)(code - 1000));
                    double x = DwgRecord.Double(value);
                    double y = 0.0;
                    double z = 0.0;

                    // Each later y or z of the point replaces the one before, as AutoCAD 2021 reads them: R12 writes a
                    // world position as x, a y and a z that count for nothing, then its y and z.
                    while (i + 1 < groups.Count && groups[i + 1].Key >= 1020 && groups[i + 1].Key <= 1033)
                    {
                        KeyValuePair<int, string> next = groups[++i];

                        if (next.Key < 1030)
                        {
                            y = DwgRecord.Double(next.Value);
                        }
                        else
                        {
                            z = DwgRecord.Double(next.Value);
                        }
                    }

                    RawDouble(values, x);
                    RawDouble(values, y);
                    RawDouble(values, z);
                    break;
                case 1040:
                case 1041:
                case 1042:
                    values.WriteByte((byte)(code - 1000));
                    RawDouble(values, DwgRecord.Double(value));
                    break;
                case 1070:
                    values.WriteByte(70);
                    int s = DwgRecord.Int(value);
                    values.WriteByte((byte)s);
                    values.WriteByte((byte)(s >> 8));
                    break;
                case 1071:
                    values.WriteByte(71);
                    int l = DwgRecord.Int(value);
                    values.WriteByte((byte)l);
                    values.WriteByte((byte)(l >> 8));
                    values.WriteByte((byte)(l >> 16));
                    values.WriteByte((byte)(l >> 24));
                    break;
            }
        }

        private void WarnTruncated(string what, long actual, int limit)
        {
            GeometryHelperLog.Warn(
                "DwgWriter: "
                    + _record.Type
                    + " "
                    + _record.Handle.ToString("X", CultureInfo.InvariantCulture)
                    + " "
                    + what
                    + " ("
                    + actual.ToString(CultureInfo.InvariantCulture)
                    + ") exceeds DWG limit "
                    + limit.ToString(CultureInfo.InvariantCulture)
                    + " and was truncated."
            );
        }

        private static void BigEndian(System.IO.Stream values, ulong handle)
        {
            for (int k = 7; k >= 0; k--)
            {
                values.WriteByte((byte)(handle >> (8 * k)));
            }
        }

        private static void RawDouble(System.IO.Stream values, double value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            values.Write(bytes, 0, 8);
        }

        /// <summary>A run of bytes written in hex, as DXF writes the groups 310 and 1004.</summary>
        internal static byte[] Unhex(string hex)
        {
            hex = hex.Trim();
            var bytes = new byte[hex.Length / 2];

            for (int i = 0; i < bytes.Length; i++)
            {
                byte.TryParse(
                    hex.Substring(2 * i, 2),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out bytes[i]
                );
            }

            return bytes;
        }

        // What every entity carries, of one kept as it was read: as WriteEntityCommon writes it, from the values kept, a table
        // record that is not written any more giving way as it does there.
        private void WriteRawEntityCommon(DwgRawObject raw)
        {
            DwgRawEntity kept = raw.Entity;
            _data.Bit(kept.Graphics != null);

            if (kept.Graphics != null)
            {
                if (R2010Plus)
                {
                    _data.BitLongLong(kept.Graphics.Length);
                }
                else
                {
                    _data.RawLong(kept.Graphics.Length);
                }

                _data.Bytes(kept.Graphics);
            }

            ulong owner = _record.Owner;
            int mode =
                owner == _modelSpace && owner != 0 ? 2
                : owner == _paperSpace && owner != 0 ? 1
                : 0;
            _data.Bits2(mode);
            _data.BitLong(Written(_record.Reactors).Count);

            if (R2004Plus)
            {
                _data.Bit(!_written.Contains(_record.XDictionary));
            }

            if (R2013Plus)
            {
                _data.Bit(kept.Sab != null);
            }

            ulong previous = 0;
            ulong next = 0;
            bool noLinks = false;

            if (!R2004Plus)
            {
                Links(out previous, out next);
                noLinks = previous != 0 && next != 0 && previous + 1 == _record.Handle && next - 1 == _record.Handle;
                _data.Bit(noLinks);
            }

            if (mode == 0)
            {
                Owner(owner);
            }

            WriteReactors();

            if (!R2004Plus && !noLinks)
            {
                _handles.RelativeHandle(_record.Handle, previous);
                _handles.RelativeHandle(_record.Handle, next);
            }

            _data.Append(raw.Bytes, kept.ColourAt, kept.ColourBits);
            _data.BitDouble(kept.LinetypeScale);
            bool linetype = kept.LinetypeKind == 3 && _written.Contains(kept.Linetype);
            bool material = kept.MaterialKind == 3 && _written.Contains(kept.Material);
            bool plotStyle = kept.PlotStyleKind == 3 && _written.Contains(kept.PlotStyle);
            _data.Bits2(kept.LinetypeKind == 3 && !linetype ? 0 : kept.LinetypeKind);

            if (R2007Plus)
            {
                _data.Bits2(kept.MaterialKind == 3 && !material ? 0 : kept.MaterialKind);
                _data.RawChar(kept.Shadow);
            }

            _data.Bits2(kept.PlotStyleKind == 3 && !plotStyle ? 0 : kept.PlotStyleKind);

            if (R2010Plus)
            {
                _data.Bit(false);
                _data.Bit(false);
                _data.Bit(false);
            }

            _data.BitShort(kept.Invisible);
            _data.RawChar(kept.LineWeight);

            if (kept.Book != 0)
            {
                H(5, _written.Contains(kept.Book) ? kept.Book : 0);
            }

            H(5, _written.Contains(kept.Layer) ? kept.Layer : _drawing.HandleOf("LAYER", "0"));

            if (linetype)
            {
                H(5, kept.Linetype);
            }

            if (material)
            {
                H(5, kept.Material);
            }

            if (plotStyle)
            {
                H(5, kept.PlotStyle);
            }
        }

        /// <summary>
        /// What every entity carries after its extended data: proxy graphics, how it is owned, its reactors and extension
        /// dictionary, its colour, linetype scale, linetype, material, plot style, visibility and lineweight, with their
        /// handles.
        /// </summary>
        private void WriteEntityCommon()
        {
            DwgGroups all = _record.Of("AcDbEntity");
            byte[] graphics = ProxyGraphics(all);
            _data.Bit(graphics != null);

            if (graphics != null)
            {
                if (R2010Plus)
                {
                    _data.BitLongLong(graphics.Length);
                }
                else
                {
                    _data.RawLong(graphics.Length);
                }

                _data.Bytes(graphics);
            }

            ulong owner = _record.Container != 0 ? _record.Container : _record.Owner;
            int mode =
                owner == _modelSpace && owner != 0 ? 2
                : owner == _paperSpace && owner != 0 ? 1
                : 0;

            if (_record.Type == "VERTEX" || _record.Type == "ATTRIB" || _record.Type == "SEQEND")
            {
                mode = 0;
            }

            _data.Bits2(mode);
            _data.BitLong(Written(_record.Reactors).Count);

            if (R2004Plus)
            {
                _data.Bit(!_written.Contains(_record.XDictionary));
            }

            if (R2013Plus)
            {
                // Whether the entity's data is in the data store: an ACIS entity's is.
                _data.Bit(
                    _record.Type == "REGION"
                        || _record.Type == "3DSOLID"
                        || _record.Type == "BODY"
                        || IsSurface(_record.Type)
                );
            }

            ulong previous = 0;
            ulong next = 0;
            bool noLinks = false;

            if (!R2004Plus)
            {
                // The links to the entity before and after in its owner's list, which AutoCAD finds from the owner's list from
                // R2004 and keeps in the entities before; left out where they are the handles one before and one after.
                Links(out previous, out next);
                noLinks = previous != 0 && next != 0 && previous + 1 == _record.Handle && next - 1 == _record.Handle;
                _data.Bit(noLinks);
            }

            if (mode == 0)
            {
                Owner(owner);
            }

            WriteReactors();

            if (!R2004Plus && !noLinks)
            {
                _handles.RelativeHandle(_record.Handle, previous);
                _handles.RelativeHandle(_record.Handle, next);
            }

            WriteEntityColour(all);
            _data.BitDouble(all.Double(48, 1.0));
            string linetype = all.Text(6, "ByLayer").Trim();
            int linetypeKind =
                linetype.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) ? 0
                : linetype.Equals("ByBlock", StringComparison.OrdinalIgnoreCase) ? 1
                : linetype.Equals("Continuous", StringComparison.OrdinalIgnoreCase) ? 2
                : 3;
            ulong linetypeHandle = linetypeKind == 3 ? _drawing.HandleOf("LTYPE", linetype) : 0;

            if (linetypeKind == 3 && !_written.Contains(linetypeHandle))
            {
                linetypeKind = 0;
            }

            _data.Bits2(linetypeKind);
            ulong material = all.Handle(347);

            if (material == 0 && R2007Plus)
            {
                int at = RoundTripMaterialAt(_record.XData);
                material = at < 0 ? 0 : DwgRecord.Hex(_record.XData[at + 1].Value);
            }

            bool hasMaterial = material != 0 && _written.Contains(material);

            if (R2007Plus)
            {
                _data.Bits2(hasMaterial ? 3 : 0);
                _data.RawChar(all.Int(284, 0));
            }

            int plotStyleType = all.Int(380, -1);
            ulong plotStyle = all.Handle(390);
            bool hasPlotStyle =
                (plotStyleType < 0 || plotStyleType == 3) && plotStyle != 0 && _written.Contains(plotStyle);

            // AutoCAD gives a SEQEND a plot style of its own, a null handle.
            // In DWG's 2-bit plot style flags, 1 is ByDictionaryDefault (DXF 380 = 2) and 2 is ByBlock (DXF 380 = 1).
            bool nullPlotStyle = _record.Type == "SEQEND";
            int plotStyleFlags =
                hasPlotStyle || nullPlotStyle ? 3
                : plotStyleType == 1 ? 2
                : plotStyleType == 2 ? 1
                : 0;
            _data.Bits2(plotStyleFlags);

            if (R2010Plus)
            {
                _data.Bit(false);
                _data.Bit(false);
                _data.Bit(false);
            }

            _data.BitShort(all.Int(60, 0));
            _data.RawChar(LineWeightIndex(all.Int(370, -1)));
            H(5, _drawing.HandleOf("LAYER", all.Text(8, "0")));

            if (linetypeKind == 3)
            {
                H(5, linetypeHandle);
            }

            if (R2007Plus && hasMaterial)
            {
                H(5, material);
            }

            if (plotStyleFlags == 3)
            {
                H(5, hasPlotStyle ? plotStyle : 0);
            }
        }

        /// <summary>
        /// The handles of the written entities before and after the entity in the list it is in (the entities of its block, the
        /// vertices or attributes of its POLYLINE or INSERT, whose SEQEND is in no list and has none); 0 for the first's before and the last's after.
        /// </summary>
        private void Links(out ulong previous, out ulong next)
        {
            if (_links == null)
            {
                _links = new Dictionary<ulong, KeyValuePair<ulong, ulong>>();

                foreach (List<DwgRecord> list in _drawing.Owned.Values)
                {
                    LinkList(list);
                }

                foreach (DwgRecord holder in _drawing.All)
                {
                    if (holder.Owned != null)
                    {
                        LinkList(holder.Owned);
                    }
                }
            }

            _links.TryGetValue(_record.Handle, out KeyValuePair<ulong, ulong> pair);
            previous = pair.Key;
            next = pair.Value;
        }

        /// <summary>Records the neighbours of each written entity of a list.</summary>
        private void LinkList(List<DwgRecord> list)
        {
            list = list.FindAll(entity => _written.Contains(entity.Handle));

            for (int i = 0; i < list.Count; i++)
            {
                _links[list[i].Handle] = new KeyValuePair<ulong, ulong>(
                    i > 0 ? list[i - 1].Handle : 0,
                    i + 1 < list.Count ? list[i + 1].Handle : 0
                );
            }
        }

        /// <summary>The proxy graphics of an entity: the size under 92 (from R2010 160), then pieces in hex under 310; null for none.</summary>
        private byte[] ProxyGraphics(DwgGroups all)
        {
            int size = all.Int(160, all.Int(92, 0));

            if (size <= 0)
            {
                return null;
            }

            var bytes = new List<byte>(Math.Min(size, 4096));

            foreach (string piece in all.Each(310))
            {
                bytes.AddRange(Unhex(piece));
            }

            byte[] graphics = bytes.Count >= size ? bytes.GetRange(0, size).ToArray() : bytes.ToArray();
            return R2007Plus ? graphics : WithAsciiTexts(graphics);
        }

        /// <summary>
        /// The proxy graphics of a drawing of R2007 or later (a size, a count and the pieces, each a size, a type and its
        /// data) as a file before R2007 holds them: a text is the piece of type 38 with its strings in 16 bits there, and the
        /// piece of type 11 with them in 8 bits here, and AutoCAD refuses a file of R2004 (ErrorStatus 53) that has the
        /// first. Each piece of type 38 is made a piece of type 11, as AutoCAD makes it when it saves such a drawing as
        /// R2004: the text, the font and the big font in 8 bits, each with its closing zero and padded to four bytes, the
        /// nine numbers before the text and the length, the one and the four numbers after it as they were, and the
        /// seven words of flags and the three of R2007 that follow the numbers left out but five. A piece that does not
        /// hold a text as expected is left out, and the size and the count follow; graphics that is not made of whole
        /// pieces is kept as it is.
        /// </summary>
        private static byte[] WithAsciiTexts(byte[] graphics)
        {
            const int Unicode = 38;

            if (graphics.Length < 8 || BitConverter.ToInt32(graphics, 0) != graphics.Length)
            {
                return graphics;
            }

            var kept = new List<byte>(graphics.Length);
            int count = 0;
            bool changed = false;

            for (int at = 8; at < graphics.Length; )
            {
                int piece = at + 8 <= graphics.Length ? BitConverter.ToInt32(graphics, at) : 0;

                if (piece < 8 || piece > graphics.Length - at)
                {
                    return graphics;
                }

                var one = new byte[piece];
                Array.Copy(graphics, at, one, 0, piece);
                at += piece;

                if (BitConverter.ToInt32(one, 4) == Unicode)
                {
                    changed = true;
                    one = AsciiText(one);

                    if (one == null)
                    {
                        continue;
                    }
                }

                kept.AddRange(one);
                count++;
            }

            if (!changed)
            {
                return graphics;
            }

            var result = new byte[8 + kept.Count];
            BitConverter.GetBytes(result.Length).CopyTo(result, 0);
            BitConverter.GetBytes(count).CopyTo(result, 4);
            kept.CopyTo(result, 8);
            return result;
        }

        /// <summary>A piece of type 38 made the piece of type 11 that holds the same text; null where it does not hold one.</summary>
        private static byte[] AsciiText(byte[] piece)
        {
            // The three points of nine numbers end at 80; then come the text, its length, the one and the four numbers and
            // five words (60 bytes), in R2007 seven words and twelve bytes more, and the font and the big font.
            const int Numbers = 80;
            int after = StringEnd(piece, Numbers, out string text);

            if (after < 0 || after + 80 >= piece.Length)
            {
                return null;
            }

            int bigFont = StringEnd(piece, after + 80, out string fontName);

            if (bigFont < 0 || StringEnd(piece, bigFont, out string big) < 0)
            {
                return null;
            }

            var ascii = new List<byte>();
            ascii.AddRange(BitConverter.GetBytes(0));
            ascii.AddRange(BitConverter.GetBytes(11));
            ascii.AddRange(new ArraySegment<byte>(piece, 8, Numbers - 8));
            AddAscii(ascii, text);
            ascii.AddRange(new ArraySegment<byte>(piece, after, 60));
            AddAscii(ascii, fontName);
            AddAscii(ascii, big);
            byte[] result = ascii.ToArray();
            BitConverter.GetBytes(result.Length).CopyTo(result, 0);
            return result;
        }

        /// <summary>
        /// The place after the string of 16 bits that stands at <paramref name="from"/> in <paramref name="piece"/>, its
        /// closing zero and the padding to four bytes (counted from the start of the piece) past it; -1 where it has no
        /// closing zero in the piece.
        /// </summary>
        private static int StringEnd(byte[] piece, int from, out string text)
        {
            text = null;
            int end = from;

            while (end + 1 < piece.Length && (piece[end] != 0 || piece[end + 1] != 0))
            {
                end += 2;
            }

            if (end + 1 >= piece.Length)
            {
                return -1;
            }

            text = Encoding.Unicode.GetString(piece, from, end - from);
            int next = from + (((end + 2 - from) + 3) & ~3);
            return next <= piece.Length ? next : -1;
        }

        /// <summary>A string in 8 bits (a letter beyond Latin-1 a question mark) with its closing zero, padded with zeros to four bytes.</summary>
        private static void AddAscii(List<byte> into, string text)
        {
            foreach (char letter in text)
            {
                into.Add(letter < 0x100 ? (byte)letter : (byte)'?');
            }

            into.Add(0);

            while (into.Count % 4 != 0)
            {
                into.Add(0);
            }
        }

        /// <summary>
        /// The colour of an entity: before R2004 a bit short of the index; from R2004 (ENC) a bit short of the index with
        /// 0x8000 for a true colour (a bit long follows) and 0x2000 for a transparency (a bit long follows).
        /// </summary>
        private void WriteEntityColour(DwgGroups all)
        {
            int index = all.Int(62, 256);

            if (!R2004Plus)
            {
                _data.BitShort(index);
                return;
            }

            RoundTripColour kept = all.Has(420) ? null : RoundTripColourOf(_record);

            if (kept != null && kept.Index != index)
            {
                // The index was changed since the data were written: it is the colour, as AutoCAD has it.
                kept = null;
            }

            bool rgb = all.Has(420) || kept != null;
            bool transparency = all.Has(440);
            string bookName = all.Has(430) ? all.Text(430) : kept?.Name;
            ulong book = bookName != null ? BookColourOf(bookName) : 0;

            if (book != 0)
            {
                // A colour of a book: its DBCOLOR, named in the handles, holds the true colour and the names.
                _data.BitShort((index & 0x1FF) | 0x8000 | 0x4000 | (transparency ? 0x2000 : 0));

                if (transparency)
                {
                    _data.BitLong(all.Int(440));
                }

                H(5, book);
                return;
            }

            int value = (index & 0x1FF) | (rgb ? 0x8000 : 0) | (transparency ? 0x2000 : 0);
            _data.BitShort(value);

            if (rgb)
            {
                _data.BitLong(unchecked((int)0xC2000000) | ((kept?.Rgb ?? all.Int(420)) & 0xFFFFFF));
            }

            if (transparency)
            {
                _data.BitLong(all.Int(440));
            }
        }

        /// <summary>
        /// A colour of a table record or a style (CMC): before R2004 a bit short of the index; from R2004 a bit short of 0,
        /// a bit long whose high byte says how it is given (0xC0 by layer, 0xC1 by block, 0xC2 a true colour, 0xC3 an
        /// index) and a byte of 0, no names following; in the form of R2004 whatever the version where <paramref name="later"/> is
        /// set, as a table style keeps its colours in a file of R2000.
        /// </summary>
        private void WriteColour(int index, int rgb = -1, string bookName = null, bool later = false)
        {
            if (!R2004Plus && !later)
            {
                _data.BitShort(index);
                return;
            }

            _data.BitShort(0);
            int value =
                rgb >= 0 ? unchecked((int)0xC2000000) | (rgb & 0xFFFFFF)
                : index == 256 ? unchecked((int)0xC0000000)
                : index == 0 ? unchecked((int)0xC1000000)
                : index == 257 ? unchecked((int)0xC8000000)
                : unchecked((int)0xC3000000) | (index & 0xFF);
            _data.BitLong(value);
            WriteColourNames(bookName);
        }

        // What follows a CMC colour of the form of R2004: which names it has, then the names.
        private void WriteColourNames(string bookName)
        {
            int split = string.IsNullOrEmpty(bookName) ? -1 : bookName.IndexOf('$');

            if (split < 0)
            {
                _data.RawChar(0);
                return;
            }

            // The names of a colour of a book, group 430 as book$colour: the colour's name, then the book's.
            _data.RawChar(3);
            T(bookName.Substring(split + 1));
            T(bookName.Substring(0, split));
        }

        /// <summary>A DBCOLOR, a colour of a book: its colour with its name and its book.</summary>
        private void WriteBookColour()
        {
            DwgGroups colour = _record.Of("AcDbColor");

            if (!R2004Plus)
            {
                _data.BitShort(colour.Int(62));
                return;
            }

            RoundTripColour kept = colour.Has(420) ? null : RoundTripColourOf(_record);

            if (kept != null)
            {
                WriteColour(kept.Index, kept.Rgb, kept.Name);
                return;
            }

            WriteColour(colour.Int(62), colour.Has(420) ? colour.Int(420) : -1, colour.Text(430));
        }

        /// <summary>The written DBCOLOR whose name (group 430) is <paramref name="name"/>; 0 for none.</summary>
        private ulong BookColourOf(string name)
        {
            DwgRecord found = _drawing.Objects.Find(record =>
                record.Type == "DBCOLOR"
                && _written.Contains(record.Handle)
                && string.Equals(
                    record.Of("AcDbColor").Has(430)
                        ? record.Of("AcDbColor").Text(430).Trim()
                        : RoundTripColourOf(record)?.Name?.Trim(),
                    name.Trim(),
                    StringComparison.Ordinal
                )
            );
            return found?.Handle ?? 0;
        }

        /// <summary>
        /// A colour AutoCAD keeps as round-trip data in a DWG of R2000, which has no true colour: its index, its true colour and
        /// the name of a colour of a book.
        /// </summary>
        private sealed class RoundTripColour
        {
            /// <summary>The index, the nearest one the file shows.</summary>
            public int Index;

            /// <summary>The red, green and blue as one number.</summary>
            public int Rgb;

            /// <summary>The name of a colour of a book (<c>book$colour</c>); null for none.</summary>
            public string Name;

            /// <summary>Where the round-trip groups of the extended data start and how many, 0 for none (a layer's are in a record).</summary>
            public int At;

            public int Count;
        }

        /// <summary>
        /// Where the material an AutoCAD 2004 file keeps as extended data starts in <paramref name="groups"/>: the index of
        /// the text <c>RTMaterial</c>, with the handle of the material (group 1005, 0 for none) after it, in the application
        /// ACAD; -1 for none.
        /// </summary>
        private static int RoundTripMaterialAt(List<KeyValuePair<int, string>> groups)
        {
            for (int i = 1; i + 1 < groups.Count; i++)
            {
                if (
                    groups[i - 1].Key == 1001
                    && groups[i - 1].Value.Trim() == "ACAD"
                    && groups[i].Key == 1000
                    && groups[i].Value.Trim() == "RTMaterial"
                    && groups[i + 1].Key == 1005
                )
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// The colour a record keeps for AutoCAD as extended data of ACAD, for a release that has no true colour: an entity
        /// has <c>RTTcAl</c>, the flags and index of its colour as a short (0x8000 for a true colour, 0x4000 for a book), the
        /// colour as a long (0xC2 and the red, green and blue) and the name of its book colour or <c>$$NoName$$</c>; a DBCOLOR
        /// has <c>DBColXD</c>, the index, the colour and the name. Null where the record has none.
        /// </summary>
        private static RoundTripColour RoundTripColourOf(DwgRecord record)
        {
            List<KeyValuePair<int, string>> groups = record.XData;

            for (int i = 0; i + 4 < groups.Count; i++)
            {
                string tag = groups[i + 1].Value.Trim();

                if (
                    groups[i].Key != 1001
                    || groups[i].Value.Trim() != "ACAD"
                    || groups[i + 1].Key != 1000
                    || !(tag == "DBColXD" || tag.StartsWith("RTTc", StringComparison.Ordinal))
                    || groups[i + 2].Key != 1070
                    || groups[i + 3].Key != 1071
                    || groups[i + 4].Key != 1000
                )
                {
                    continue;
                }

                int colour = DwgRecord.Int(groups[i + 3].Value);

                if ((colour >> 24 & 0xFF) != 0xC2)
                {
                    return null;
                }

                string name = groups[i + 4].Value;
                return new RoundTripColour
                {
                    Index = DwgRecord.Int(groups[i + 2].Value) & 0x1FF,
                    Rgb = colour & 0xFFFFFF,
                    Name = name.Trim() == "$$NoName$$" || name.Length == 0 ? null : name,
                    At = i + 1,
                    Count = 4,
                };
            }

            return null;
        }

        /// <summary>
        /// Looks up <paramref name="entryName"/> in the extension dictionary of <paramref name="owner"/>, pairing each
        /// group 3 with its following handle (hard owner 360 or soft owner 350). When <paramref name="requireSoleEntry"/> is
        /// true, returns null if the dictionary holds any other entries.
        /// </summary>
        private DwgRecord FindExtensionDictionaryEntry(DwgRecord owner, string entryName, bool requireSoleEntry = false)
        {
            if (owner == null || owner.XDictionary == 0)
            {
                return null;
            }

            DwgRecord found = FindDictionaryEntry(_drawing.Find(owner.XDictionary), entryName, out int count);
            return found == null || (requireSoleEntry && count != 1) ? null : found;
        }

        private DwgRecord FindDictionaryEntry(DwgRecord dictionary, string entryName, out int count)
        {
            count = 0;

            if (dictionary == null || dictionary.Type != "DICTIONARY")
            {
                return null;
            }

            ulong found = 0;
            string pending = null;

            foreach (KeyValuePair<int, string> group in dictionary.Of("AcDbDictionary").All)
            {
                if (group.Key == 3)
                {
                    pending = group.Value.Trim();
                }
                else if (pending != null && (group.Key == 360 || group.Key == 350))
                {
                    count++;

                    if (pending == entryName)
                    {
                        found = DwgRecord.Hex(group.Value);
                    }

                    pending = null;
                }
            }

            return found == 0 ? null : _drawing.Find(found);
        }

        /// <summary>
        /// The colour of a layer in the record AutoCAD keeps it in for a release that has no true colour: the extension
        /// dictionary holding <c>ACAD_XREC_ROUNDTRIP</c> alone, whose XRECORD is <c>COLORACI</c> and an index, <c>COLORTRUE</c>
        /// and the colour and, for a colour of a book, <c>COLORNAME</c> and its name. Null for a layer with none.
        /// </summary>
        private RoundTripColour RoundTripColourOfLayer(DwgRecord layer)
        {
            if (layer.Type != "LAYER")
            {
                return null;
            }

            DwgRecord record = FindExtensionDictionaryEntry(layer, "ACAD_XREC_ROUNDTRIP", true);

            if (record == null || record.Type != "XRECORD")
            {
                return null;
            }

            var found = new RoundTripColour { Index = -1, Rgb = -1 };
            var groups = new List<KeyValuePair<int, string>>(record.Of("AcDbXrecord").All);

            for (int i = 0; i + 1 < groups.Count; i++)
            {
                if (groups[i].Key != 102)
                {
                    continue;
                }

                switch (groups[i].Value.Trim())
                {
                    case "COLORACI" when groups[i + 1].Key == 70:
                        found.Index = DwgRecord.Int(groups[i + 1].Value);
                        break;
                    case "COLORTRUE" when groups[i + 1].Key == 90:
                        found.Rgb = DwgRecord.Int(groups[i + 1].Value) & 0xFFFFFF;
                        break;
                    case "COLORNAME" when groups[i + 1].Key == 1:
                        found.Name = groups[i + 1].Value;
                        break;
                    case "{ACAD_REACTORS":
                    case "}":
                        break;
                    default:
                        return null;
                }
            }

            return found.Index >= 0 && found.Rgb >= 0 ? found : null;
        }

        /// <summary>
        /// Whether a record is the round-trip data of a layer's colour that is written into the layer's own colour from R2004:
        /// its extension dictionary and the XRECORD in it.
        /// </summary>
        public bool IsRoundTripOfLayerColour(DwgRecord record) =>
            IsRoundTripRecord(record, owner => RoundTripColourOfLayer(owner) != null);

        /// <summary>
        /// Whether <paramref name="record"/> is an extension dictionary (or an XRECORD directly owned by one) whose owner
        /// satisfies <paramref name="matchesOwner"/>.
        /// </summary>
        private bool IsRoundTripRecord(DwgRecord record, Func<DwgRecord, bool> matchesOwner)
        {
            if (record.Type == "XRECORD")
            {
                record = _drawing.Find(record.Owner);

                if (record == null || record.Type != "DICTIONARY")
                {
                    return false;
                }
            }
            else if (record.Type != "DICTIONARY")
            {
                return false;
            }

            DwgRecord owner = _drawing.Find(record.Owner);
            return owner != null && owner.XDictionary == record.Handle && matchesOwner(owner);
        }

        /// <summary>The radians AutoCAD 2021 makes of <paramref name="degrees"/> (see <c>DwgObjectReader.Degrees</c>).</summary>
        internal static double Radians(double degrees) => degrees / (180.0 / Math.PI);

        private static bool IsDefaultExtrusion(double[] extrusion) =>
            extrusion[0] == 0.0 && extrusion[1] == 0.0 && extrusion[2] == 1.0;

        private void WriteBody(int type)
        {
            switch (type)
            {
                case 0x01:
                    WriteText(0);
                    return;
                case 0x02:
                    WriteText(1);
                    return;
                case 0x03:
                    WriteText(2);
                    return;
                case 0x04:
                    T(_record.Of("AcDbBlockBegin").Text(2));
                    return;
                case 0x05:
                case 0x06:
                    return;
                case 0x07:
                    WriteInsert(false);
                    return;
                case 0x08:
                    WriteInsert(true);
                    return;
                case 0x0A:
                    WriteVertex2D();
                    return;
                case 0x0B:
                case 0x0C:
                case 0x0D:
                    WriteVertex3D();
                    return;
                case 0x0E:
                    WriteFaceRecord();
                    return;
                case 0x0F:
                    WritePolyline2D();
                    return;
                case 0x10:
                    WritePolyline3D();
                    return;
                case 0x11:
                    WriteCircle(true);
                    return;
                case 0x12:
                    WriteCircle(false);
                    return;
                case 0x13:
                    WriteLine();
                    return;
                case 0x14:
                case 0x15:
                case 0x16:
                case 0x17:
                case 0x18:
                case 0x19:
                case 0x1A:
                    WriteDimension(type);
                    return;
                case 0x1B:
                    WritePoint();
                    return;
                case 0x1C:
                    WriteFace();
                    return;
                case 0x1D:
                    WritePolyfaceMesh();
                    return;
                case 0x1E:
                    WritePolygonMesh();
                    return;
                case 0x1F:
                case 0x20:
                    WriteSolid();
                    return;
                case 0x21:
                    WriteShape();
                    return;
                case 0x22:
                    WriteViewport();
                    return;
                case 0x25:
                case 0x27:
                    WriteModelerGeometry(false);
                    return;
                case 0x26:
                    WriteModelerGeometry(true);
                    return;
                case 0x2D:
                    WriteLeader();
                    return;
                case 0x2E:
                    WriteTolerance();
                    return;
                case 0x2F:
                    WriteMLine();
                    return;
                case 0x4A:
                    WriteOle2Frame();
                    return;
                case 0x4E:
                    WriteHatch();
                    return;
                case 0x23:
                    WriteEllipse();
                    return;
                case 0x24:
                    WriteSpline();
                    return;
                case 0x28:
                case 0x29:
                    WriteRay();
                    return;
                case 0x2A:
                    WriteDictionary(false);
                    return;
                case 0x2C:
                    WriteMText();
                    return;
                case 0x30:
                case 0x32:
                case 0x34:
                case 0x38:
                case 0x3C:
                case 0x3E:
                case 0x40:
                case 0x42:
                case 0x44:
                    WriteControl(type);
                    return;
                case 0x46:
                    WriteViewportHeaderControl();
                    return;
                case 0x47:
                    WriteViewportHeader();
                    return;
                case 0x31:
                    WriteBlockHeader();
                    return;
                case 0x33:
                    WriteLayer();
                    return;
                case 0x35:
                    WriteStyle();
                    return;
                case 0x39:
                    WriteLinetype();
                    return;
                case 0x3D:
                    WriteView();
                    return;
                case 0x3F:
                    WriteUcs();
                    return;
                case 0x41:
                    WriteVport();
                    return;
                case 0x43:
                    WriteAppId();
                    return;
                case 0x45:
                    WriteDimStyle();
                    return;
                case 0x48:
                    WriteGroup();
                    return;
                case 0x49:
                    WriteMLineStyle();
                    return;
                case 0x4D:
                    WriteLwPolyline();
                    return;
                case 0x4F:
                    WriteXRecord();
                    return;
                case 0x50:
                    return;
                case 0x52:
                    WriteLayout();
                    return;
            }

            Encoder(_record.Type)?.Invoke();
        }
    }
}
