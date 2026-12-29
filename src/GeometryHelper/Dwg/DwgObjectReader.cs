using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <summary>A class of the classes section: the names an object type of 500 and up stands for.</summary>
    internal sealed class DwgClass
    {
        /// <summary>The number of the class; an object of this class carries it as its type.</summary>
        public int Number;

        /// <summary>The proxy flags, group 90 of the DXF class.</summary>
        public int ProxyFlags;

        /// <summary>The name of the application, group 3.</summary>
        public byte[] Application;

        /// <summary>The name of the C++ class, group 2.</summary>
        public byte[] CppName;

        /// <summary>The name of the DXF record, group 1.</summary>
        public byte[] DxfName;

        /// <summary>Whether the class was a proxy when the file was written, group 280.</summary>
        public bool WasZombie;

        /// <summary>Whether objects of the class are entities, group 281.</summary>
        public bool IsEntity;

        /// <summary>From R2004 the number of objects of the class in the drawing, group 91; -1 before.</summary>
        public int Count = -1;

        /// <summary>
        /// The classes of a file of <paramref name="version"/>, read from the data of their section. From R2004 the data
        /// start with the highest class number and three values more, and each class carries the count of its objects and
        /// four values more; from R2007 they start with their size in bits, and their texts are UTF-16 in a stream at their
        /// end, found as an object finds its own.
        /// </summary>
        public static List<DwgClass> ReadAll(byte[] data, string version)
        {
            int number = DwgContainer.NumberOf(version);
            var classes = new List<DwgClass>();
            var reader = new DwgBitReader(data);
            DwgBitReader strings = null;
            long end = reader.End;

            if (number >= 1021)
            {
                long bits = (uint)reader.RawLong();

                if (bits <= 32 || bits > reader.End)
                {
                    throw new FormatException("The DWG classes name more data than they hold.");
                }

                end = DwgBitReader.StringStream(data, 32, bits - 1, out strings);
                reader = new DwgBitReader(data, 32, end);
                reader.BitShort();
                reader.RawChar();
                reader.RawChar();
                reader.Bit();
            }
            else if (number >= 1018)
            {
                reader.BitShort();
                reader.RawChar();
                reader.RawChar();
                reader.Bit();
            }

            // Before R2007 the data is padded to whole bytes; a class takes far more than the three bytes asked for here.
            while (strings != null ? reader.Remaining > 0 : reader.Remaining >= 24)
            {
                var one = new DwgClass();
                one.Number = reader.BitShort();
                one.ProxyFlags = reader.BitShort();
                one.Application =
                    strings != null ? strings.TextUnicode()
                    : number >= 1021 ? new byte[0]
                    : reader.Text();
                one.CppName =
                    strings != null ? strings.TextUnicode()
                    : number >= 1021 ? new byte[0]
                    : reader.Text();
                one.DxfName =
                    strings != null ? strings.TextUnicode()
                    : number >= 1021 ? new byte[0]
                    : reader.Text();
                one.WasZombie = reader.Bit();
                one.IsEntity = reader.BitShort() == 0x1F2;

                if (number >= 1018)
                {
                    one.Count = reader.BitLong();
                    reader.BitLong();
                    reader.BitLong();
                    reader.BitLong();
                    reader.BitLong();
                }

                classes.Add(one);
            }

            return classes;
        }
    }

    /// <summary>
    /// Decodes the objects of a DWG file of R2000 into <see cref="DwgObject"/> records. An object is its size, its type,
    /// the data every object carries, the data of its type, and at the end the handles the data refers to; the two runs
    /// are read side by side. The field orders follow the Open Design Specification for .dwg files and the reader of
    /// ACadSharp (MIT), whose notice stands in THIRD-PARTY-NOTICES.md.
    /// </summary>
    internal sealed partial class DwgObjectReader
    {
        internal static readonly int[] LineWeights =
        {
            0,
            5,
            9,
            13,
            15,
            18,
            20,
            25,
            30,
            35,
            40,
            50,
            53,
            60,
            70,
            80,
            90,
            100,
            106,
            120,
            140,
            158,
            200,
            211,
        };

        private static readonly Dictionary<int, string> FixedTypes = new Dictionary<int, string>
        {
            { 0x01, "TEXT" },
            { 0x02, "ATTRIB" },
            { 0x03, "ATTDEF" },
            { 0x04, "BLOCK" },
            { 0x05, "ENDBLK" },
            { 0x06, "SEQEND" },
            { 0x07, "INSERT" },
            { 0x08, "INSERT" },
            { 0x0A, "VERTEX" },
            { 0x0B, "VERTEX" },
            { 0x0C, "VERTEX" },
            { 0x0D, "VERTEX" },
            { 0x0E, "VERTEX" },
            { 0x0F, "POLYLINE" },
            { 0x10, "POLYLINE" },
            { 0x11, "ARC" },
            { 0x12, "CIRCLE" },
            { 0x13, "LINE" },
            { 0x14, "DIMENSION" },
            { 0x15, "DIMENSION" },
            { 0x16, "DIMENSION" },
            { 0x17, "DIMENSION" },
            { 0x18, "DIMENSION" },
            { 0x19, "DIMENSION" },
            { 0x1A, "DIMENSION" },
            { 0x1B, "POINT" },
            { 0x1C, "3DFACE" },
            { 0x1D, "POLYLINE" },
            { 0x1E, "POLYLINE" },
            { 0x1F, "SOLID" },
            { 0x20, "TRACE" },
            { 0x21, "SHAPE" },
            { 0x22, "VIEWPORT" },
            { 0x23, "ELLIPSE" },
            { 0x24, "SPLINE" },
            { 0x25, "REGION" },
            { 0x26, "3DSOLID" },
            { 0x27, "BODY" },
            { 0x28, "RAY" },
            { 0x29, "XLINE" },
            { 0x2A, "DICTIONARY" },
            { 0x2B, "OLEFRAME" },
            { 0x2C, "MTEXT" },
            { 0x2D, "LEADER" },
            { 0x2E, "TOLERANCE" },
            { 0x2F, "MLINE" },
            { 0x30, "BLOCK_RECORD" },
            { 0x31, "BLOCK_RECORD" },
            { 0x32, "LAYER" },
            { 0x33, "LAYER" },
            { 0x34, "STYLE" },
            { 0x35, "STYLE" },
            { 0x38, "LTYPE" },
            { 0x39, "LTYPE" },
            { 0x3C, "VIEW" },
            { 0x3D, "VIEW" },
            { 0x3E, "UCS" },
            { 0x3F, "UCS" },
            { 0x40, "VPORT" },
            { 0x41, "VPORT" },
            { 0x42, "APPID" },
            { 0x43, "APPID" },
            { 0x44, "DIMSTYLE" },
            { 0x45, "DIMSTYLE" },
            { 0x46, "VP_ENT_HDR" },
            { 0x47, "VP_ENT_HDR" },
            { 0x48, "GROUP" },
            { 0x49, "MLINESTYLE" },
            { 0x4A, "OLE2FRAME" },
            { 0x4B, "DUMMY" },
            { 0x4C, "LONG_TRANSACTION" },
            { 0x4D, "LWPOLYLINE" },
            { 0x4E, "HATCH" },
            { 0x4F, "XRECORD" },
            { 0x50, "ACDBPLACEHOLDER" },
            { 0x51, "VBA_PROJECT" },
            { 0x52, "LAYOUT" },
            { 0x1F2, "ACAD_PROXY_ENTITY" },
            { 0x1F3, "ACAD_PROXY_OBJECT" },
        };

        private readonly byte[] _file;
        private readonly int _version;
        private readonly Dictionary<int, DwgClass> _classes = new Dictionary<int, DwgClass>();

        private readonly List<DwgClass> _classList;
        private readonly string _versionName;

        /// <summary>
        /// Where the object of a handle starts, from the object map, for the objects a decoder reads beside its own (the
        /// cell styles of a table's style); none where it is not set.
        /// </summary>
        public Func<ulong, long?> OffsetOf { get; set; }
        private DwgBitReader _data;
        private DwgBitReader _handles;
        private DwgBitReader _strings;
        private DwgObject _object;

        /// <summary>
        /// A reader of the objects in <paramref name="file"/>, a DWG of <paramref name="version"/> (such as <c>AC1018</c>),
        /// whose types of 500 and up are of <paramref name="classes"/>.
        /// </summary>
        public DwgObjectReader(byte[] file, List<DwgClass> classes, string version)
        {
            _file = file;
            _classList = classes;
            _versionName = version;
            _version = DwgContainer.NumberOf(version);

            foreach (DwgClass one in classes)
            {
                _classes[one.Number] = one;
            }
        }

        /// <summary>Whether the file is of R2004 (AC1018) or later.</summary>
        private bool R2004Plus => _version >= 1018;

        /// <summary>Whether the file is of R2007 (AC1021) or later: texts in a stream of their own, as UTF-16.</summary>
        private bool R2007Plus => _version >= 1021;

        /// <summary>Whether the file is of R2010 (AC1024) or later.</summary>
        private bool R2010Plus => _version >= 1024;

        /// <summary>Whether the file is of R2013 (AC1027) or later.</summary>
        private bool R2013Plus => _version >= 1027;

        /// <summary>Whether the file is of R2018 (AC1032) or later.</summary>
        private bool R2018Plus => _version >= 1032;

        /// <summary>A text of the object: before R2007 in the data as bytes of the code page, from R2007 in the string stream as UTF-16, returned as UTF-8.</summary>
        private byte[] T()
        {
            if (!R2007Plus)
            {
                return _data.Text();
            }

            return _strings == null ? new byte[0] : _strings.TextUnicode();
        }

        /// <summary>The lineweight in hundredths of a millimetre for the index a DWG stores: -1 by layer, -2 by block, -3 the default.</summary>
        public static int LineWeight(int index)
        {
            if (index >= 0 && index < LineWeights.Length)
            {
                return LineWeights[index];
            }

            return index == 30 ? -2
                : index == 31 ? -3
                : -1;
        }

        /// <summary>
        /// The name of the type of the object at <paramref name="offset"/>, read from its head alone, which a broken object
        /// may still say though the rest of it cannot be read or its check sum is wrong; "UNKNOWN" where not even that is.
        /// </summary>
        public string NameAt(long offset)
        {
            try
            {
                var head = new DwgBitReader(_file, offset * 8, _file.LongLength * 8);
                head.ModularShort();

                if (R2010Plus)
                {
                    head.ModularChar(false);
                }

                var data = new DwgBitReader(_file, head.Position, _file.LongLength * 8);
                int type = R2010Plus ? data.ObjectType() : data.BitShort();

                return FixedTypes.TryGetValue(type, out string name) ? name
                    : _classes.TryGetValue(type, out DwgClass ofClass) ? Encoding.ASCII.GetString(ofClass.DxfName)
                    : "UNKNOWN";
            }
            catch (FormatException)
            {
                return "UNKNOWN";
            }
        }

        /// <summary>
        /// Decodes the object that the object map places at <paramref name="offset"/> under <paramref name="handle"/>.
        /// Throws <see cref="FormatException"/> where the object is broken: it runs past the file, its check sum is wrong,
        /// it carries another handle, or its data end before the last value of its type.
        /// </summary>
        [MethodImpl(DwgJit.Hot)]
        public DwgObject Read(ulong handle, long offset)
        {
            var head = new DwgBitReader(_file, offset * 8, _file.LongLength * 8);
            long size = head.ModularShort();
            long handleBits = R2010Plus ? head.ModularChar(false) : 0;
            long start = head.Position / 8;

            if (size <= 0 || start + size + 2 > _file.LongLength)
            {
                throw new FormatException("The object runs past the end of the file.");
            }

            int crc = _file[start + size] | (_file[start + size + 1] << 8);

            if (crc != DwgCrc.Of(_file, offset, start - offset + size, DwgCrc.Seed))
            {
                throw new FormatException("The object has a wrong check sum.");
            }

            long end = (start + size) * 8;
            var data = new DwgBitReader(_file, start * 8, end);
            int type;
            long handlesAt;

            if (R2010Plus)
            {
                // From R2010 the head gives the size of the handles, which close the object.
                type = data.ObjectType();
                handlesAt = end - handleBits;
            }
            else
            {
                type = data.BitShort();
                handlesAt = (start * 8) + (uint)data.RawLong();
            }

            if (handleBits < 0 || handlesAt < data.Position || handlesAt > end)
            {
                throw new FormatException("The object places its handles outside itself.");
            }

            long dataEnd = handlesAt;
            _strings = null;

            if (R2007Plus)
            {
                dataEnd = DwgBitReader.StringStream(_file, data.Position, handlesAt - 1, out _strings);
            }

            _data = new DwgBitReader(_file, data.Position, dataEnd);
            _handles = new DwgBitReader(_file, handlesAt, end);
            _object = new DwgObject { Type = type };
            _leftContent = null;
            _object.Handle = _data.Handle();

            if (_object.Handle != handle)
            {
                throw new FormatException(
                    "The object carries the handle "
                        + _object.Handle.ToString("X", CultureInfo.InvariantCulture)
                        + ", not the one the object map gives it."
                );
            }

            DwgClass ofClass = null;

            if (FixedTypes.TryGetValue(type, out string name))
            {
                _object.Name = name;
                _object.IsEntity =
                    type < 0x2A
                    || (type >= 0x2B && type <= 0x2F)
                    || type == 0x4A
                    || type == 0x4D
                    || type == 0x4E
                    || type == 0x1F2;
            }
            else if (_classes.TryGetValue(type, out ofClass))
            {
                _object.Name = Encoding.ASCII.GetString(ofClass.DxfName);
                _object.IsEntity = ofClass.IsEntity;
            }
            else
            {
                _object.Name = "TYPE" + type.ToString(CultureInfo.InvariantCulture);
            }

            // An object of a class may be one not read, which is kept as the file holds it.
            // An index of layers or of space is not kept: it goes stale at the first edit, and AutoCAD makes it again.
            bool keepable = ofClass != null && _object.Name != "LAYER_INDEX" && _object.Name != "SPATIAL_INDEX";
            List<KeyValuePair<ulong, byte[]>> extended = ReadExtendedData(keepable);
            bool inDataStore = false;

            if (_object.IsEntity)
            {
                ReadEntityCommon();
                inDataStore = _entityInStore;
            }
            else
            {
                int reactors = Count(_data.BitLong());
                bool noDictionary = ReadDictionaryFlags(out inDataStore);
                _object.Owner = H();
                ReadReactors(reactors, noDictionary);
            }

            long dataAt = _data.Position;
            long stringsAt = _strings?.Position ?? 0;
            long handlesFrom = _handles.Position;
            bool associative =
                _object.Name.StartsWith("ACDBASSOC", StringComparison.Ordinal)
                || _object.Name == "ASSOCDIMDEPENDENCYBODY";

            try
            {
                _object.Decoded = ReadBody(type);
            }
            catch (FormatException)
                when ((associative || _object.Name.StartsWith("ACSH_", StringComparison.Ordinal)) && keepable)
            {
                // A layout not met: the object is kept as the file holds it, as one of a class not read.
                _object.Decoded = false;
            }

            // Data kept in the data store are not in the object, so such an object is left out; those of an entity are the
            // SAB of its record there, which the transcoder gives it. A network or an action that is read is kept so too:
            // where it names an object of a class not read, such as the action body of a surface, the DXF leaves it out and
            // a DWG of the same layout holds it again. So is a graph, which a solid's history owns and no DXF of the read says,
            // and so are the records of a history, which go with it.
            bool graph = _object.Name == "ACAD_EVALUATION_GRAPH";

            bool history = _object.Name.StartsWith("ACSH_", StringComparison.Ordinal);

            if ((!_object.Decoded || associative || graph || history) && keepable && (_object.IsEntity || !inDataStore))
            {
                long first = offset * 8;
                // One whose handles cannot be read again is damaged: it is only named where the drawing is saved.
                long handlesTo = EndOfHandles(handlesFrom, end);
                byte[] bytes = null;

                if (handlesTo >= 0)
                {
                    bytes = new byte[(int)(start + size - offset)];
                    Array.Copy(_file, offset, bytes, 0, bytes.Length);
                }

                _object.Raw = new DwgRawObject
                {
                    Name = _object.Name,
                    Version = _version,
                    Handle = _object.Handle,
                    Owner = _object.Owner,
                    Reactors = _object.HasReactors ? _object.Reactors : null,
                    XDictionary = _object.XDictionary,
                    ExtendedData = extended,
                    Bytes = bytes,
                    DataAt = (int)(dataAt - first),
                    DataBits = (int)(dataEnd - dataAt),
                    StringsAt = _strings == null ? 0 : (int)(stringsAt - first),
                    StringBits = _strings == null ? 0 : (int)(_strings.End - stringsAt),
                    HandlesAt = (int)(handlesFrom - first),
                    HandleBits = handlesTo < 0 ? 0 : (int)(handlesTo - handlesFrom),
                    Entity = _object.IsEntity ? RawEntity(first) : null,
                    Content = _leftContent,
                };
                _object.EntityInStore = _object.IsEntity && inDataStore;
            }

            return _object;
        }

        // What ReadEntityCommon met last of the entity, for one that is kept as the file holds it.
        private bool _entityInStore;
        private long _colourAt,
            _colourEnd;
        private double _linetypeScale;
        private int _linetypeKind,
            _materialKind,
            _plotStyleKind,
            _shadow,
            _invisible,
            _lineWeightByte;
        private ulong _linetypeHandle,
            _materialHandle,
            _plotStyleHandle;

        private DwgRawEntity RawEntity(long first) =>
            new DwgRawEntity
            {
                ColourAt = (int)(_colourAt - first),
                ColourBits = (int)(_colourEnd - _colourAt),
                Layer = _object.Layer,
                Book = _colourBook,
                LinetypeScale = _linetypeScale,
                LinetypeKind = _linetypeKind,
                Linetype = _linetypeHandle,
                MaterialKind = _materialKind,
                Material = _materialHandle,
                PlotStyleKind = _plotStyleKind,
                PlotStyle = _plotStyleHandle,
                Shadow = _shadow,
                Invisible = _invisible,
                LineWeight = _lineWeightByte,
                Graphics = _object.ProxyGraphics,
            };

        private ulong _colourBook;

        // Where the handles from a bit end: an object ends at a whole byte, and the bits that fill it up are no handle. -1 where
        // one of them is longer than a handle can be.
        private long EndOfHandles(long from, long end)
        {
            var handles = new DwgBitReader(_file, from, end);

            while (handles.Remaining >= 8)
            {
                long at = handles.Position;
                handles.Bits(4);
                int count = (int)handles.Bits(4);

                if (count * 8 > handles.Remaining)
                {
                    return at;
                }

                if (count > 8)
                {
                    return -1;
                }

                handles.Position += count * 8;
            }

            return handles.Position;
        }

        /// <summary>
        /// The flags after the count of reactors: from R2004 a bit set where the object has no extension dictionary, from
        /// R2013 a bit for data kept in the data store. Returns whether the extension dictionary is left out.
        /// </summary>
        [MethodImpl(DwgJit.Hot)]
        private bool ReadDictionaryFlags() => ReadDictionaryFlags(out _);

        [MethodImpl(DwgJit.Hot)]
        private bool ReadDictionaryFlags(out bool inDataStore)
        {
            bool noDictionary = R2004Plus && _data.Bit();
            inDataStore = R2013Plus && _data.Bit();
            return noDictionary;
        }

        /// <summary>The next handle of the handles of the object, counted from the object's own where it is a relative one.</summary>
        [MethodImpl(DwgJit.Hot)]
        private ulong H() => _handles.Handle(_object.Handle);

        /// <summary>A count read from the file, refused where the object cannot hold that many values of even one bit each.</summary>
        [MethodImpl(DwgJit.Hot)]
        private int Count(long count) => Count(count, 1);

        /// <summary>A count read from the file, refused where the object cannot hold that many values of <paramref name="minBitsPerItem"/> bits each.</summary>
        [MethodImpl(DwgJit.Hot)]
        private int Count(long count, int minBitsPerItem)
        {
            if (count < 0 || count > (_data.Remaining + _handles.Remaining) / minBitsPerItem)
            {
                throw new FormatException("The object names more values than it has room for.");
            }

            return (int)count;
        }

        /// <summary>A bounded initial collection capacity so an inflated count never pre-allocates before values are read.</summary>
        private static int InitialCapacity(int count) => Math.Min(count, 1024);

        [MethodImpl(DwgJit.Hot)]
        private void ReadReactors(int count, bool noDictionary)
        {
            for (int i = 0; i < count; i++)
            {
                _object.Reactors.Add(H());
            }

            if (!noDictionary)
            {
                _object.XDictionary = H();
            }
        }

        [MethodImpl(DwgJit.Hot)]
        private void ReadEntityCommon()
        {
            if (_data.Bit())
            {
                // The proxy graphics: a picture of the entity for the programs that cannot draw it.
                long graphics = R2010Plus ? _data.BitLongLong() : _data.RawLong();

                if (graphics < 0 || graphics * 8 > _data.Remaining)
                {
                    throw new FormatException("The proxy graphics of the entity run past its end.");
                }

                // DXF carries it too (groups 92 or 160, then 310), where AutoCAD saved it: the newer entities in an older file.
                _object.ProxyGraphics = _data.Bytes((int)graphics);
            }

            _object.EntityMode = _data.Bits2();
            int reactors = Count(_data.BitLong());
            bool noDictionary = ReadDictionaryFlags(out _entityInStore);
            bool noLinks = R2004Plus || _data.Bit();
            _colourAt = _data.Position;
            DwgColour colour = R2004Plus ? ReadEntityColour() : new DwgColour { Index = _data.BitShort() };
            _colourEnd = _data.Position;
            double linetypeScale = _data.BitDouble();
            int linetype = _data.Bits2();
            int material = R2007Plus ? _data.Bits2() : 0;

            _shadow = R2007Plus ? _data.RawChar() : 0;

            int plotStyle = _data.Bits2();
            int visualStyles = 0;

            if (R2010Plus)
            {
                visualStyles = (_data.Bit() ? 1 : 0) + (_data.Bit() ? 1 : 0) + (_data.Bit() ? 1 : 0);
            }

            int invisible = _data.BitShort();
            int weight = _data.RawChar();
            int lineWeight = LineWeight(weight);
            _linetypeScale = linetypeScale;
            _linetypeKind = linetype;
            _materialKind = material;
            _plotStyleKind = plotStyle;
            _invisible = invisible;
            _lineWeightByte = weight;

            if (_object.EntityMode == 0)
            {
                _object.Owner = H();
            }

            ReadReactors(reactors, noDictionary);

            if (R2004Plus)
            {
                // From R2004 no entity names the next; the owner lists them.
                _object.Next = 0;
            }
            else if (noLinks)
            {
                _object.Next = _object.Handle + 1;
            }
            else
            {
                H();
                _object.Next = H();
            }

            if (colour.HasBook)
            {
                colour.Book = H();
            }

            _colourBook = colour.HasBook ? colour.Book : 0;
            _object.Layer = H();
            _linetypeHandle = 0;

            switch (linetype)
            {
                case 1:
                    _object.Common.Add(new DwgGroup(6, "ByBlock"));
                    break;
                case 2:
                    _object.Common.Add(new DwgGroup(6, "Continuous"));
                    break;
                case 3:
                    _linetypeHandle = H();
                    _object.Common.Add(new DwgGroup(6, new DwgName(_linetypeHandle, "ByLayer")));
                    break;
            }

            ulong materialHandle = material == 3 ? H() : 0;

            ulong plotStyleHandle = plotStyle == 3 ? H() : 0;
            _materialHandle = materialHandle;
            _plotStyleHandle = plotStyleHandle;

            for (int i = 0; i < visualStyles; i++)
            {
                H();
            }

            if (materialHandle != 0)
            {
                _object.Common.Add(new DwgGroup(347, new DwgOwnMaterial(materialHandle)));
            }
            else if (material == 1 || material == 2)
            {
                // ByBlock and Global have a flag and no handle in a DWG; DXF names their objects as any other.
                _object.Common.Add(new DwgGroup(347, new DwgStandardMaterial(material == 1 ? "ByBlock" : "Global")));
            }

            if (colour.HasBook)
            {
                // The index, the true colour and the name are those of the DBCOLOR the handle leads to; the transcoder writes them.
                _object.Common.Add(new DwgGroup(62, new DwgBookColour(colour.Book, colour.Index)));

                if (colour.Transparency != -1)
                {
                    _object.Common.Add(DwgGroup.Whole(440, colour.Transparency));
                }
            }
            else
            {
                AddColour(_object.Common, colour, true);
            }

            if (linetypeScale != 1.0)
            {
                _object.Common.Add(DwgGroup.Real(48, linetypeScale));
            }

            if ((invisible & 1) != 0)
            {
                _object.Common.Add(DwgGroup.Whole(60, 1));
            }

            if (lineWeight != -1)
            {
                _object.Common.Add(DwgGroup.Whole(370, lineWeight));
            }

            // In DWG's 2-bit plot style flags, 1 is ByDictionaryDefault (DXF 380 = 2) and 2 is ByBlock (DXF 380 = 1).
            if (plotStyle == 1)
            {
                _object.Common.Add(DwgGroup.Whole(380, 2));
            }
            else if (plotStyle == 2)
            {
                _object.Common.Add(DwgGroup.Whole(380, 1));
            }
            else if (plotStyle == 3 && plotStyleHandle != 0)
            {
                _object.Common.Add(new DwgGroup(390, plotStyleHandle));
            }
        }

        /// <summary>
        /// The colour of an entity from R2004 (ENC): a bit short whose low bits are the colour index and whose high bits say
        /// what follows: 0x8000 a true colour as a bit long, 0x4000 a colour of a book named in the handles, 0x2000 a
        /// transparency as a bit long.
        /// </summary>
        [MethodImpl(DwgJit.Hot)]
        private DwgColour ReadEntityColour()
        {
            int value = _data.BitShort() & 0xFFFF;
            var colour = new DwgColour { Index = value & 0x1FF };
            colour.HasBook = (value & 0x4000) != 0;

            // A colour of a book sets 0x8000 too, but its true colour is in its DBCOLOR, not here.
            if ((value & 0x8000) != 0 && !colour.HasBook)
            {
                int raw = _data.BitLong();

                switch ((raw >> 24) & 0xFF)
                {
                    case 0xC0:
                        colour.Index = 256;
                        break;
                    case 0xC1:
                        colour.Index = 0;
                        break;
                    case 0xC3:
                        colour.Index = raw & 0xFF;
                        break;
                    case 0xC8:
                        break;
                    default:
                        colour.Rgb = raw & 0xFFFFFF;

                        if (colour.Index == 0 || colour.Index == 256)
                        {
                            colour.Index = GeometryHelper.Dxf.DxfColor.OfRgb(colour.Rgb, null).ColorIndex;
                        }

                        break;
                }
            }

            if ((value & 0x2000) != 0)
            {
                colour.Transparency = _data.BitLong();
            }

            return colour;
        }

        /// <summary>
        /// A colour of a table record or a style (CMC): before R2004 a bit short of the colour index; from R2004 a bit short
        /// of the index, a bit long whose high byte says how the colour is given (0xC0 by layer, 0xC1 by block, 0xC2 a true
        /// colour in the low three bytes, 0xC3 an index in the low byte), and a byte saying a colour name and a book name
        /// follow as texts.
        /// </summary>
        private DwgColour ReadColour() => ReadColour(R2004Plus);

        /// <summary>A CMC colour, of the form of R2004 where <paramref name="later"/> is set, as a type newer than R2004 keeps it in an older file.</summary>
        private DwgColour ReadColour(bool later)
        {
            var colour = new DwgColour { Index = _data.BitShort() };

            if (!later)
            {
                colour.Raw =
                    colour.Index == 256 ? unchecked((int)0xC0000000)
                    : colour.Index == 0 ? unchecked((int)0xC1000000)
                    : unchecked((int)0xC3000000) | (colour.Index & 0xFF);
                return colour;
            }

            int rgb = _data.BitLong();
            int names = _data.RawChar();
            colour.Raw = rgb;

            switch ((rgb >> 24) & 0xFF)
            {
                case 0xC0:
                    colour.Index = 256;
                    break;
                case 0xC1:
                    colour.Index = 0;
                    break;
                case 0xC2:
                    // DXF writes a true colour with the nearest index of the palette; the index the file holds beside it is not that.
                    colour.Rgb = rgb & 0xFFFFFF;
                    colour.Index = GeometryHelper.Dxf.DxfColor.OfRgb(colour.Rgb, null).ColorIndex;
                    break;
                case 0xC3:
                    colour.Index = rgb & 0xFF;
                    break;
            }

            if ((names & 1) != 0)
            {
                colour.Name = T();
            }

            if ((names & 2) != 0)
            {
                colour.BookName = T();
            }

            return colour;
        }

        /// <summary>
        /// Adds the groups of a colour: <paramref name="indexCode"/> the index (of an entity only where it is not by layer),
        /// <paramref name="rgbCode"/> a true colour, <paramref name="nameCode"/> the name of a colour of a book, 440 a
        /// transparency.
        /// </summary>
        private static void AddColour(
            List<DwgGroup> groups,
            DwgColour colour,
            bool entity,
            int indexCode = 62,
            int rgbCode = 420,
            int nameCode = 430
        )
        {
            if (!entity || colour.Index != 256)
            {
                groups.Add(DwgGroup.Whole(indexCode, colour.Index));
            }

            if (colour.Rgb >= 0 && rgbCode >= 0)
            {
                groups.Add(DwgGroup.Whole(rgbCode, colour.Rgb));
            }

            if (colour.Name != null && colour.Name.Length > 0)
            {
                groups.Add(
                    new DwgGroup(
                        nameCode,
                        colour.BookName != null && colour.BookName.Length > 0
                            ? Join(colour.BookName, colour.Name)
                            : colour.Name
                    )
                );
            }

            if (colour.Transparency != -1)
            {
                groups.Add(DwgGroup.Whole(440, colour.Transparency));
            }
        }

        /// <summary>The name DXF gives a colour of a book: the book, a dollar sign, the colour.</summary>
        internal static byte[] Join(byte[] book, byte[] name)
        {
            var joined = new byte[book.Length + 1 + name.Length];
            Array.Copy(book, joined, book.Length);
            joined[book.Length] = (byte)'$';
            Array.Copy(name, 0, joined, book.Length + 1, name.Length);
            return joined;
        }

        /// <summary>
        /// The extended data: for each application a size, the handle of its APPID and that many bytes of values, each a
        /// byte saying its kind (the DXF group less 1000) and the value. A text is a byte of length, a short of code page
        /// and the bytes before R2007, a short of length and UTF-16 characters from R2007.
        /// </summary>
        [MethodImpl(DwgJit.Hot)]
        private List<KeyValuePair<ulong, byte[]>> ReadExtendedData(bool keepBytes)
        {
            List<KeyValuePair<ulong, byte[]>> kept = null;

            while (true)
            {
                int size = _data.BitShort();

                if (size == 0)
                {
                    return kept;
                }

                ulong application = _data.Handle(_object.Handle);
                long end = _data.Position + (size * 8L);

                if (size < 0 || end > _data.End)
                {
                    throw new FormatException("The extended data of the object run past its end.");
                }

                var values = new DwgBitReader(_file, _data.Position, end);

                if (keepBytes)
                {
                    var bytes = new DwgBitReader(_file, _data.Position, end).Bytes(size);
                    (kept ?? (kept = new List<KeyValuePair<ulong, byte[]>>())).Add(
                        new KeyValuePair<ulong, byte[]>(application, bytes)
                    );
                }

                _data.Position = end;
                _object.XData.Add(new DwgGroup(1001, new DwgName(application)));

                while (values.Remaining >= 8)
                {
                    int kind = values.RawChar();

                    switch (kind)
                    {
                        case 0:
                            if (R2007Plus)
                            {
                                _object.XData.Add(new DwgGroup(1000, values.TextUnicodeRaw()));
                                break;
                            }

                            // A length of two bytes, then the code page, one byte.
                            int length = values.RawShort();
                            values.RawChar();
                            _object.XData.Add(new DwgGroup(1000, values.Bytes(length)));
                            break;
                        case 2:
                            _object.XData.Add(new DwgGroup(1002, values.RawChar() == 0 ? "{" : "}"));
                            break;
                        case 3:
                            _object.XData.Add(new DwgGroup(1003, new DwgName(BigEndianHandle(values))));
                            break;
                        case 4:
                            _object.XData.Add(new DwgGroup(1004, Hex(values.Bytes(values.RawChar()))));
                            break;
                        case 5:
                            _object.XData.Add(new DwgGroup(1005, BigEndianHandle(values)));
                            break;
                        case 10:
                        case 11:
                        case 12:
                        case 13:
                            double[] point = values.RawPoint3();
                            _object.XData.Add(new DwgGroup(1000 + kind, point[0]));
                            _object.XData.Add(new DwgGroup(1010 + kind, point[1]));
                            _object.XData.Add(new DwgGroup(1020 + kind, point[2]));
                            break;
                        case 40:
                        case 41:
                        case 42:
                            _object.XData.Add(new DwgGroup(1000 + kind, values.RawDouble()));
                            break;
                        case 70:
                            _object.XData.Add(new DwgGroup(1070, values.RawShort()));
                            break;
                        case 71:
                            _object.XData.Add(new DwgGroup(1071, values.RawLong()));
                            break;
                        default:
                            throw new FormatException(
                                "The extended data of the object have a value of the unknown kind "
                                    + kind.ToString(CultureInfo.InvariantCulture)
                                    + "."
                            );
                    }
                }
            }
        }

        private static ulong BigEndianHandle(DwgBitReader reader)
        {
            ulong handle = 0;

            for (int i = 0; i < 8; i++)
            {
                handle = (handle << 8) | reader.RawChar();
            }

            return handle;
        }

        private static string Hex(byte[] bytes) => Hex(bytes, 0, bytes.Length);

        private static string Hex(byte[] bytes, int start, int count)
        {
            var text = new StringBuilder(count * 2);

            for (int i = start; i < start + count; i++)
            {
                text.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        // The pair of Degrees and Radians is one: AutoCAD 2021 reads a degree text as degrees / 57.29577951308232 (86 of 100
        // typed angles to the bit, against 71 for degrees * pi / 180), and radians * 57.29577951308232 reads its radians back.
        internal static double Degrees(double radians) => radians * (180.0 / Math.PI);

        private static bool IsDefaultExtrusion(double[] extrusion) =>
            extrusion[0] == 0.0 && extrusion[1] == 0.0 && extrusion[2] == 1.0;

        /// <summary>Adds a group where <paramref name="value"/> is not the 0 that DXF leaves out.</summary>
        private void AddNonZero(int code, double value)
        {
            if (value != 0.0)
            {
                _object.Add(code, value);
            }
        }

        /// <summary>Adds a group where <paramref name="value"/> is not the 0 that DXF leaves out.</summary>
        private void AddNonZero(int code, int value)
        {
            if (value != 0)
            {
                _object.Add(code, value);
            }
        }

        private void AddExtrusion(double[] extrusion)
        {
            if (!IsDefaultExtrusion(extrusion))
            {
                _object.AddPoint(210, extrusion);
            }
        }

        /// <summary>Decodes the data of the type; false for a type that is not read.</summary>
        [MethodImpl(DwgJit.Hot)]
        private bool ReadBody(int type)
        {
            switch (type)
            {
                case 0x01:
                    return ReadText(0);
                case 0x02:
                    return ReadText(1);
                case 0x03:
                    return ReadText(2);
                case 0x04:
                    _object.RecordName = T();
                    return true;
                case 0x05:
                    _object.Add(100, "AcDbBlockEnd");
                    return true;
                case 0x06:
                    return true;
                case 0x07:
                    ReadInsert(false);
                    return true;
                case 0x08:
                    ReadInsert(true);
                    return true;
                case 0x0A:
                    ReadVertex2D();
                    return true;
                case 0x0B:
                    ReadVertex3D("AcDb3dPolylineVertex");
                    return true;
                case 0x0C:
                    ReadVertex3D("AcDbPolygonMeshVertex");
                    return true;
                case 0x0D:
                    ReadVertex3D("AcDbPolyFaceMeshVertex");
                    return true;
                case 0x0E:
                    ReadFaceRecord();
                    return true;
                case 0x0F:
                    ReadPolyline2D();
                    return true;
                case 0x10:
                    ReadPolyline3D();
                    return true;
                case 0x11:
                    ReadCircle(true);
                    return true;
                case 0x12:
                    ReadCircle(false);
                    return true;
                case 0x13:
                    ReadLine();
                    return true;
                case 0x14:
                case 0x15:
                case 0x16:
                case 0x17:
                case 0x18:
                case 0x19:
                case 0x1A:
                    ReadDimension(type);
                    return true;
                case 0x1B:
                    ReadPoint();
                    return true;
                case 0x1C:
                    ReadFace();
                    return true;
                case 0x1D:
                    ReadPolyfaceMesh();
                    return true;
                case 0x1E:
                    ReadPolygonMesh();
                    return true;
                case 0x1F:
                case 0x20:
                    ReadSolid();
                    return true;
                case 0x21:
                    ReadShape();
                    return true;
                case 0x22:
                    ReadViewport();
                    return true;
                case 0x23:
                    ReadEllipse();
                    return true;
                case 0x24:
                    ReadSpline();
                    return true;
                case 0x25:
                case 0x27:
                    return ReadModelerGeometry(false);
                case 0x26:
                    return ReadModelerGeometry(true);
                case 0x28:
                    ReadRay("AcDbRay");
                    return true;
                case 0x29:
                    ReadRay("AcDbXline");
                    return true;
                case 0x2A:
                    ReadDictionary(false);
                    return true;
                case 0x2C:
                    ReadMText();
                    return true;
                case 0x2D:
                    ReadLeader();
                    return true;
                case 0x2E:
                    ReadTolerance();
                    return true;
                case 0x2F:
                    ReadMLine();
                    return true;
                case 0x30:
                case 0x32:
                case 0x34:
                case 0x38:
                case 0x3C:
                case 0x3E:
                case 0x40:
                case 0x42:
                case 0x44:
                case 0x46:
                    ReadControl(type);
                    return true;
                case 0x31:
                    ReadBlockHeader();
                    return true;
                case 0x33:
                    ReadLayer();
                    return true;
                case 0x35:
                    ReadStyle();
                    return true;
                case 0x39:
                    ReadLinetype();
                    return true;
                case 0x3D:
                    ReadView();
                    return true;
                case 0x3F:
                    ReadUcs();
                    return true;
                case 0x41:
                    ReadVport();
                    return true;
                case 0x43:
                    ReadAppId();
                    return true;
                case 0x45:
                    ReadDimStyle();
                    return true;
                case 0x48:
                    ReadGroup();
                    return true;
                case 0x49:
                    ReadMLineStyle();
                    return true;
                case 0x4D:
                    ReadLwPolyline();
                    return true;
                case 0x4E:
                    ReadHatch();
                    return true;
                case 0x4F:
                    ReadXRecord();
                    return true;
                case 0x50:
                    return true;
                case 0x4A:
                    ReadOle2Frame();
                    return true;
                case 0x52:
                    ReadLayout();
                    return true;
            }

            switch (_object.Name)
            {
                case "ACDBDICTIONARYWDFLT":
                    ReadDictionary(true);
                    return true;
                case "DICTIONARYVAR":
                    ReadDictionaryVariable();
                    return true;
                case "SCALE":
                    ReadScale();
                    return true;
                case "ACDBPLACEHOLDER":
                    return true;
                case "LAYOUT":
                    ReadLayout();
                    return true;
                case "PLOTSETTINGS":
                    ReadPlotSettings();
                    return true;
                case "XRECORD":
                    ReadXRecord();
                    return true;
                case "LWPOLYLINE":
                    ReadLwPolyline();
                    return true;
                case "HATCH":
                    ReadHatch();
                    return true;
                case "HELIX":
                    ReadHelix();
                    return true;
                case "MULTILEADER":
                    ReadMultiLeader();
                    return true;
                case "MLEADERSTYLE":
                    ReadMultiLeaderStyle();
                    return true;
                case "IMAGE":
                    ReadRasterImage("AcDbRasterImage");
                    return true;
                case "WIPEOUT":
                    ReadRasterImage("AcDbWipeout");
                    return true;
                case "IMAGEDEF":
                    ReadImageDefinition();
                    return true;
                case "IMAGEDEF_REACTOR":
                    ReadImageDefinitionReactor();
                    return true;
                case "PDFUNDERLAY":
                case "DWFUNDERLAY":
                case "DGNUNDERLAY":
                    ReadPdfUnderlay();
                    return true;
                case "PDFDEFINITION":
                case "DWFDEFINITION":
                case "DGNDEFINITION":
                    ReadPdfDefinition();
                    return true;
                case "DBCOLOR":
                    ReadBookColour();
                    return true;
                case "RASTERVARIABLES":
                    ReadRasterVariables();
                    return true;
                case "SPATIAL_FILTER":
                    ReadSpatialFilter();
                    return true;
                case "LAYER_FILTER":
                    ReadLayerFilter();
                    return true;
                case "ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION":
                    ReadDynamicBlockPurgePreventer();
                    return true;
                case "ACAD_EVALUATION_GRAPH":
                    ReadEvaluationGraph();
                    return true;
                case "ACSH_HISTORY_CLASS":
                    ReadShHistory();
                    return true;
                case "ACSH_BOX_CLASS":
                    ReadShLengths("AcDbShBox", 3);
                    return true;
                case "ACSH_WEDGE_CLASS":
                    ReadShLengths("AcDbShWedge", 3);
                    return true;
                case "ACSH_CYLINDER_CLASS":
                    ReadShLengths("AcDbShCylinder", 4);
                    return true;
                case "ACSH_CONE_CLASS":
                    ReadShCone();
                    return true;
                case "ACSH_SPHERE_CLASS":
                    ReadShLengths("AcDbShSphere", 1);
                    return true;
                case "ACSH_TORUS_CLASS":
                    ReadShLengths("AcDbShTorus", 2);
                    return true;
                case "ACSH_PYRAMID_CLASS":
                    ReadShPyramid();
                    return true;
                case "ACSH_BOOLEAN_CLASS":
                    ReadShBoolean();
                    return true;
                case "ACSH_FILLET_CLASS":
                    ReadShFillet();
                    return true;
                case "ACSH_CHAMFER_CLASS":
                    ReadShChamfer();
                    return true;
                case "ACSH_EXTRUSION_CLASS":
                    ReadShExtrusion();
                    return true;
                case "ACSH_REVOLVE_CLASS":
                    ReadShRevolve();
                    return true;
                case "ACSH_SWEEP_CLASS":
                    ReadShSweep();
                    return true;
                case "ACSH_LOFT_CLASS":
                    ReadShLoft();
                    return true;
                case "ACSH_BREP_CLASS":
                    ReadShBrep();
                    return true;
                case "BLOCKGRIPLOCATIONCOMPONENT":
                    ReadBlockGripLocationComponent();
                    return true;
                case "BLOCKLINEARGRIP":
                    ReadBlockLinearGrip();
                    return true;
                case "BLOCKLINEARPARAMETER":
                    ReadBlockLinearParameter();
                    return true;
                case "BLOCKSTRETCHACTION":
                    ReadBlockStretchAction();
                    return true;
                case "BLOCKVISIBILITYPARAMETER":
                    ReadBlockVisibilityParameter();
                    return true;
                case "BLOCKVISIBILITYGRIP":
                    ReadPlainGrip("AcDbBlockVisibilityGrip");
                    return true;
                case "BLOCKFLIPPARAMETER":
                    ReadBlockFlipParameter();
                    return true;
                case "BLOCKFLIPGRIP":
                    ReadBlockFlipGrip();
                    return true;
                case "BLOCKFLIPACTION":
                    ReadBlockFlipAction();
                    return true;
                case "BLOCKROTATIONPARAMETER":
                    ReadBlockRotationParameter();
                    return true;
                case "BLOCKROTATIONGRIP":
                    ReadPlainGrip("AcDbBlockRotationGrip");
                    return true;
                case "BLOCKROTATEACTION":
                    ReadBlockRotateAction();
                    return true;
                case "BLOCKXYPARAMETER":
                    ReadBlockXYParameter();
                    return true;
                case "BLOCKXYGRIP":
                    ReadPlainGrip("AcDbBlockXYGrip");
                    return true;
                case "BLOCKPOLARPARAMETER":
                    ReadBlockPolarParameter();
                    return true;
                case "BLOCKPOLARGRIP":
                    ReadPlainGrip("AcDbBlockPolarGrip");
                    return true;
                case "BLOCKPOLARSTRETCHACTION":
                    ReadBlockPolarStretchAction();
                    return true;
                case "BLOCKMOVEACTION":
                    ReadBlockMoveAction();
                    return true;
                case "BLOCKSCALEACTION":
                    ReadBlockScaleAction();
                    return true;
                case "BLOCKARRAYACTION":
                    ReadBlockArrayAction();
                    return true;
                case "BLOCKLOOKUPPARAMETER":
                    ReadBlockLookupParameter();
                    return true;
                case "BLOCKLOOKUPGRIP":
                    ReadPlainGrip("AcDbBlockLookUpGrip");
                    return true;
                case "BLOCKLOOKUPACTION":
                    ReadBlockLookupAction();
                    return true;
                case "BLOCKALIGNMENTPARAMETER":
                    ReadBlockAlignmentParameter();
                    return true;
                case "BLOCKALIGNMENTGRIP":
                    ReadBlockAlignmentGrip();
                    return true;
                case "BLOCKPOINTPARAMETER":
                    ReadBlockPointParameter();
                    return true;
                case "BLOCKBASEPOINTPARAMETER":
                    ReadBlockBasePointParameter();
                    return true;
                case "ACDB_DYNAMICBLOCKPROXYNODE":
                    ReadDynamicBlockProxyNode();
                    return true;
                case "BLOCKUSERPARAMETER":
                    ReadBlockUserParameter();
                    return true;
                case "BLOCKPROPERTIESTABLE":
                    ReadBlockPropertiesTable();
                    return true;
                case "BLOCKPROPERTIESTABLEGRIP":
                    ReadBlockGrip();
                    return true;
                case "ACDB_BLOCKREPRESENTATION_DATA":
                    ReadBlockRepresentationData();
                    return true;
                case "WIPEOUTVARIABLES":
                    ReadWipeoutVariables();
                    return true;
                case "ACAD_TABLE":
                    return ReadTable();
                case "TABLESTYLE":
                    return ReadTableStyle();
                case "TABLECONTENT":
                    return ReadTableContentObject();
                case "CELLSTYLEMAP":
                    ReadCellStyleMapObject();
                    return true;
                case "TABLEGEOMETRY":
                    ReadTableGeometry();
                    return true;
                case "DATATABLE":
                case "ACDBDATATABLE":
                    return ReadDataTable();
                case "MATERIAL":
                    ReadMaterial();
                    return true;
                case "VISUALSTYLE":
                    ReadVisualStyle();
                    return true;
                case "ACDBDETAILVIEWSTYLE":
                    ReadDetailViewStyle();
                    return true;
                case "ACDBSECTIONVIEWSTYLE":
                    ReadSectionViewStyle();
                    return true;
                case "SORTENTSTABLE":
                    ReadSortEntitiesTable();
                    return true;
                case "FIELDLIST":
                    ReadFieldList();
                    return true;
                case "FIELD":
                    ReadField();
                    return true;
                case "DATALINK":
                    ReadDataLink();
                    return true;
                case "ACDBASSOCPERSSUBENTMANAGER":
                    ReadAssocPersSubentManager();
                    return true;
                case "ACDBPERSSUBENTMANAGER":
                    ReadPersSubentManager();
                    return true;
                case "ACDBASSOCVARIABLE":
                    ReadAssocVariable();
                    return true;
                case "ACDBASSOCNETWORK":
                    ReadAssocNetwork();
                    return true;
                case "ACDBASSOCACTION":
                    ReadAssocActionObject();
                    return true;
                case "ACDBASSOCARRAYACTIONBODY":
                    ReadAssocArrayActionBody(false);
                    return true;
                case "ACDBASSOCARRAYMODIFYACTIONBODY":
                    ReadAssocArrayActionBody(true);
                    return true;
                case "AcDbCenterMarkActionBody":
                case "AcDbCenterLineActionBody":
                    ReadAssocSmartCenterActionBody();
                    return true;
                case "ACDBASSOCVERTEXACTIONPARAM":
                    ReadAssocVertexActionParam();
                    return true;
                case "ACDBASSOCEDGEACTIONPARAM":
                    ReadAssocEdgeActionParam();
                    return true;
                case "ACDBASSOC2DCONSTRAINTGROUP":
                    ReadAssocConstraintGroup();
                    return true;
                case "ACDBASSOCDEPENDENCY":
                    ReadAssocDependency();
                    return true;
                case "BREAKDATA":
                    ReadBreakData();
                    return true;
                case "ACDB_TEXTOBJECTCONTEXTDATA_CLASS":
                    ReadTextObjectContextData();
                    return true;
                case "ACDB_MTEXTOBJECTCONTEXTDATA_CLASS":
                    ReadMTextObjectContextData();
                    return true;
                case "ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS":
                    ReadMTextAttributeObjectContextData();
                    return true;
                case "ACDB_BLKREFOBJECTCONTEXTDATA_CLASS":
                    ReadBlockReferenceObjectContextData();
                    return true;
                case "ACDB_HATCHSCALECONTEXTDATA_CLASS":
                    ReadHatchScaleObjectContextData();
                    return true;
                case "ACDB_HATCHVIEWCONTEXTDATA_CLASS":
                    ReadHatchViewObjectContextData();
                    return true;
                case "ACDB_MLEADEROBJECTCONTEXTDATA_CLASS":
                    ReadMLeaderObjectContextData();
                    return true;
                case "ACDB_LEADEROBJECTCONTEXTDATA_CLASS":
                    ReadLeaderObjectContextData();
                    return true;
                case "ACDB_FCFOBJECTCONTEXTDATA_CLASS":
                    ReadFcfObjectContextData();
                    return true;
                case "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(null, 0, "AcDbAlignedDimensionObjectContextData", 1);
                    return true;
                case "ACDB_RADIMOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(null, 0, "AcDbRadialDimensionObjectContextData", 1);
                    return true;
                case "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(null, 0, "AcDbDiametricDimensionObjectContextData", 2);
                    return true;
                case "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(null, 0, "AcDbAngularDimensionObjectContextData", 1);
                    return true;
                case "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(null, 0, "AcDbOrdinateDimensionObjectContextData", 2);
                    return true;
                case "ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS":
                    ReadDimensionObjectContextData(
                        "AcDbRadialDimensionObjectContextData",
                        1,
                        "AcDbRadialDimensionLargeObjectContextData",
                        2
                    );
                    return true;
                case "ARC_DIMENSION":
                    ReadDimension(-1);
                    return true;
                case "LARGE_RADIAL_DIMENSION":
                    ReadDimension(-2);
                    return true;
                case "DIMASSOC":
                    ReadDimAssoc();
                    return true;
                case "ACDBASSOCGEOMDEPENDENCY":
                    ReadAssocGeomDependency();
                    return true;
                case "ACDBASSOCVALUEDEPENDENCY":
                    ReadAssocValueDependency();
                    return true;
                case "ASSOCDIMDEPENDENCYBODY":
                    ReadAssocDependencyBody("AcDbAssocDimDependencyBody");
                    return true;
                case "BLOCKPARAMDEPENDENCYBODY":
                    ReadAssocDependencyBody("AcDbBlockParameterDependencyBody");
                    return true;
                case "BLOCKHORIZONTALCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockHorizontalConstraintParameter");
                    return true;
                case "BLOCKVERTICALCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockVerticalConstraintParameter");
                    return true;
                case "BLOCKALIGNEDCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockAlignedConstraintParameter");
                    return true;
                case "BLOCKRADIALCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockRadialConstraintParameter");
                    return true;
                case "BLOCKANGULARCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockAngularConstraintParameter");
                    return true;
                case "BLOCKDIAMETRICCONSTRAINTPARAMETER":
                    ReadBlockConstraintParameter("AcDbBlockDiametricConstraintParameter");
                    return true;
                case "SURFACE":
                case "PLANESURFACE":
                case "NURBSURFACE":
                case "EXTRUDEDSURFACE":
                case "REVOLVEDSURFACE":
                case "LOFTEDSURFACE":
                case "SWEPTSURFACE":
                    return ReadSurface(_object.Name);
                default:
                    return false;
            }
        }
    }
}
