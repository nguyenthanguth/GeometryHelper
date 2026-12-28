using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dwg
{
    /// <summary>
    /// An object of a class the reader does not decode, kept as the file holds it so that a DWG saved of the drawing holds
    /// it again: what every object carries (handle, owner, reactors, extension dictionary) as values, and its extended
    /// data and the data of its class as the bits of the file. The handles keep their numbers from reading to writing, so
    /// the handles inside the bits still name the same objects. Such an object is no part of the DXF of the drawing.
    /// </summary>
    internal sealed class DwgRawObject
    {
        /// <summary>The DXF name of its class, such as <c>VLO-VL_U</c>, what <c>vlax-ldata-put</c> writes.</summary>
        public string Name;

        /// <summary>The version of the file it was read from, as a number: 1032 for AC1032.</summary>
        public int Version;

        /// <summary>The handle.</summary>
        public ulong Handle;

        /// <summary>The handle of the owner.</summary>
        public ulong Owner;

        /// <summary>The handles of the persistent reactors; null for none.</summary>
        public List<ulong> Reactors;

        /// <summary>The name its owner dictionary gave it, where the DXF leaves the entry out; null else.</summary>
        public string Entry;

        /// <summary>The handle of the extension dictionary; 0 for none.</summary>
        public ulong XDictionary;

        /// <summary>The extended data: for each application the handle of its APPID and its bytes; null for none.</summary>
        public List<KeyValuePair<ulong, byte[]>> ExtendedData;

        /// <summary>The object as the file holds it, from its first byte to its last.</summary>
        public byte[] Bytes;

        /// <summary>Where in <see cref="Bytes"/> the data of the class are, in bits: their first and how many.</summary>
        public int DataAt,
            DataBits;

        /// <summary>Where its texts are (from R2007), in bits.</summary>
        public int StringsAt,
            StringBits;

        /// <summary>Where the handles of the class are, past those every object carries, in bits.</summary>
        public int HandlesAt,
            HandleBits;

        /// <summary>
        /// What an entity carries that an object does not; null for an object. An entity that cannot be kept has this and
        /// no <see cref="Bytes"/>: it is only named where a drawing is saved.
        /// </summary>
        public DwgRawEntity Entity;

        /// <summary>
        /// For an ACDBASSOCNETWORK: the actions it lists, each with its group code (360 where it owns it), and the last index
        /// it gave one; a network made since under its name is merged with it. Null for every other object.
        /// </summary>
        public List<KeyValuePair<int, ulong>> Actions;

        /// <summary>The last index a network gave an action.</summary>
        public int LastIndex;

        /// <summary>For an ACDBASSOCVARIABLE: its name, which no other of its network is to be given. Null for every other object.</summary>
        public string Variable;

        /// <summary>
        /// What was read of a TABLECONTENT kept as the file holds it, with what the DXF of the read cannot say, as the
        /// attributes of a block in a cell: the content made anew of a changed table takes its cells of several contents, its
        /// attributes and its looks from it.
        /// </summary>
        public DwgTableContent Content;

        /// <summary>The same object owned by another record, as an entity that goes to another block.</summary>
        internal DwgRawObject OwnedBy(ulong owner)
        {
            var copy = (DwgRawObject)MemberwiseClone();
            copy.Owner = owner;
            return copy;
        }

        /// <summary>The same entity on the layer of the handle <paramref name="layer"/>, everything else shared.</summary>
        public DwgRawObject OnLayer(ulong layer)
        {
            var moved = (DwgRawObject)MemberwiseClone();
            moved.Entity = Entity.OnLayer(layer);
            return moved;
        }

        /// <summary>
        /// Whether it is the dependency (ACDBASSOCDEPENDENCY) of the action that makes the entity of a handle: its second flag
        /// says the action writes what it depends on, its first handle.
        /// </summary>
        public bool Makes(ulong entity)
        {
            if (Bytes == null || Name != "ACDBASSOCDEPENDENCY")
            {
                return false;
            }

            var data = new DwgBitReader(Bytes, DataAt, DataAt + DataBits);
            data.BitLong();
            data.BitLong();
            data.Bit();
            return data.Bit()
                && new DwgBitReader(Bytes, HandlesAt, HandlesAt + HandleBits).Handle(Handle, out _) == entity;
        }

        /// <summary>
        /// The same action (ACDBASSOCACTION), or body of one, with the lengths among its values scaled, those whose unit is 1;
        /// itself where it holds none. An action holds its values from version 2 on, the version of R2013, its body before.
        /// </summary>
        public DwgRawObject WithLengthsScaled(double scale)
        {
            bool action = Name == "ACDBASSOCACTION";

            if (Bytes == null || (!action && !Name.EndsWith("ACTIONBODY", System.StringComparison.Ordinal)))
            {
                return this;
            }

            var data = new DwgBitReader(Bytes, DataAt, DataAt + DataBits);
            var made = new DwgBitWriter();
            long copied = DataAt;

            if (action != data.BitLong() >= 2)
            {
                return this;
            }

            // The status and two indices of an action, then a flag for each dependency; the version of the values of a body.
            for (int i = 0; i < (action ? 3 : 1); i++)
            {
                data.BitLong();
            }

            for (int left = action ? data.BitLong() : 0; left > 0; left--)
            {
                data.Bit();
            }

            // A number, the count of the parameters, which are handles, and a number.
            for (int i = 0; i < 3; i++)
            {
                data.BitLong();
            }

            for (int left = data.BitLong(); left > 0; left--)
            {
                data.BitLong();

                // The texts stand apart from R2007 on.
                if (Version < 1021)
                {
                    data.Text();
                }

                bool length = data.BitLong() == 1;

                for (int values = data.BitLong(); values > 0; values--)
                {
                    switch (data.BitShort())
                    {
                        case -9999:
                            break;
                        case 1 when Version < 1021:
                            data.Text();
                            break;
                        case 1:
                            break;
                        case 40:
                            long at = data.Position;
                            double value = data.BitDouble();

                            if (length)
                            {
                                made.Append(Bytes, copied, at - copied);
                                made.BitDouble(value * scale);
                                copied = data.Position;
                            }

                            break;
                        case 70:
                            data.BitShort();
                            break;
                        case 90:
                            data.BitLong();
                            break;
                        default:
                            return this;
                    }
                }
            }

            if (copied == DataAt)
            {
                return this;
            }

            // The new data go before the bytes of the object, whose texts and handles stay as they are.
            made.Append(Bytes, copied, DataAt + DataBits - copied);
            var scaled = (DwgRawObject)MemberwiseClone();
            scaled.DataAt = 0;
            scaled.DataBits = (int)made.Position;
            made.PadToByte();
            byte[] head = made.ToArray();
            scaled.Bytes = new byte[head.Length + Bytes.Length];
            head.CopyTo(scaled.Bytes, 0);
            Bytes.CopyTo(scaled.Bytes, head.Length);
            scaled.StringsAt += 8 * head.Length;
            scaled.HandlesAt += 8 * head.Length;
            return scaled;
        }

        /// <summary>
        /// A record of <c>vlax-ldata-put</c> without the objects it names that <paramref name="written"/> says are not there, as
        /// AutoCAD 2021 writes it after LAYDEL or ERASE: their handles dropped, the values left numbered anew, and each
        /// reference to one gone written <c>(&amp;VLO-E . -1)</c>, which reads as nil. Null for an object of another class, one
        /// that names nothing gone and one that is not laid out so.
        /// </summary>
        public DwgRawObject WithoutGone(Func<ulong, bool> written)
        {
            if (Bytes == null || Name != "VLO-VL_U")
            {
                return null;
            }

            // The number of AutoCAD's records, the length of the text, the count of the values it takes from outside the text,
            // each as a byte of its kind (1 a handle, 2 a real, which follows it), and the text in bytes.
            var data = new DwgBitReader(Bytes, DataAt, DataAt + DataBits);
            var handles = new DwgBitReader(Bytes, HandlesAt, HandlesAt + HandleBits);
            var values = new DwgBitWriter();
            var named = new DwgBitWriter();
            var places = new List<int>();
            int number = data.BitLong();
            int length = data.BitLong();
            int count = data.BitLong();
            int left = 0;
            bool gone = false;

            for (int i = 0; i < count; i++)
            {
                if (data.Remaining < 8)
                {
                    return null;
                }

                int kind = data.RawChar();
                long at = data.Position;

                if (kind == 2 && data.Remaining >= 2)
                {
                    data.BitDouble();
                }
                else if (kind == 1 && handles.Remaining >= 8)
                {
                    long from = handles.Position;
                    ulong target = handles.Handle(Handle, out _);

                    if (target != 0 && !written(target))
                    {
                        places.Add(-1);
                        gone = true;
                        continue;
                    }

                    named.Append(Bytes, from, handles.Position - from);
                }
                else
                {
                    return null;
                }

                places.Add(left++);
                values.RawChar(kind);
                values.Append(Bytes, at, data.Position - at);
            }

            if (!gone || handles.Remaining >= 8 || length < 0 || data.Remaining != 8L * length)
            {
                return null;
            }

            byte[] text = Renumbered(data.Bytes(length), places);
            var made = new DwgBitWriter();
            made.BitLong(number);
            made.BitLong(text.Length);
            made.BitLong(left);
            made.Append(values);
            made.Bytes(text);
            int bits = (int)made.Position;
            made.PadToByte();
            byte[] head = made.ToArray();
            int handleBits = (int)named.Position;
            named.PadToByte();
            byte[] tail = named.ToArray();

            var kept = (DwgRawObject)MemberwiseClone();
            kept.Bytes = new byte[head.Length + tail.Length];
            head.CopyTo(kept.Bytes, 0);
            tail.CopyTo(kept.Bytes, head.Length);
            kept.DataAt = 0;
            kept.DataBits = bits;
            kept.StringsAt = 0;
            kept.StringBits = 0;
            kept.HandlesAt = 8 * head.Length;
            kept.HandleBits = handleBits;
            return kept;
        }

        // The text with the number of each reference, &VLO-E . n to a handle or &VLO-R . n to a real, put as its value now
        // stands; what a string of the text holds is left as it is.
        private static byte[] Renumbered(byte[] text, List<int> places)
        {
            var made = new List<byte>(text.Length);
            bool quoted = false;

            for (int i = 0; i < text.Length; i++)
            {
                made.Add(text[i]);

                if (quoted && text[i] == '\\' && i + 1 < text.Length)
                {
                    made.Add(text[++i]);
                }
                else if (text[i] == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted && text[i] == '&' && IsReference(text, i))
                {
                    int at = i + 9;
                    int end = at;
                    int place = 0;

                    while (end < text.Length && end < at + 9 && text[end] >= '0' && text[end] <= '9')
                    {
                        place = (10 * place) + text[end++] - '0';
                    }

                    if (end > at && place < places.Count)
                    {
                        // Past "VLO-E . ", which stands as it is.
                        for (int k = i + 1; k < at; k++)
                        {
                            made.Add(text[k]);
                        }

                        foreach (char digit in places[place].ToString(CultureInfo.InvariantCulture))
                        {
                            made.Add((byte)digit);
                        }

                        i = end - 1;
                    }
                }
            }

            return made.ToArray();
        }

        private static bool IsReference(byte[] text, int at) =>
            at + 9 < text.Length
            && text[at + 1] == 'V'
            && text[at + 2] == 'L'
            && text[at + 3] == 'O'
            && text[at + 4] == '-'
            && (text[at + 5] == 'E' || text[at + 5] == 'R')
            && text[at + 6] == ' '
            && text[at + 7] == '.'
            && text[at + 8] == ' ';

        /// <summary>
        /// Adds to <paramref name="handles"/> the handles it names: of an entity its layer, linetype, material, plot style
        /// and colour of a book; every handle of its class; the applications of its extended data and the layers that data
        /// name (1003). What it names so is in use.
        /// </summary>
        public void AddNamedHandles(HashSet<ulong> handles)
        {
            if (Bytes == null)
            {
                return;
            }

            if (Entity != null)
            {
                handles.Add(Entity.Layer);
                handles.Add(Entity.Linetype);
                handles.Add(Entity.Material);
                handles.Add(Entity.PlotStyle);
                handles.Add(Entity.Book);
            }

            var named = new DwgBitReader(Bytes, HandlesAt, HandlesAt + HandleBits);

            while (named.Remaining >= 8)
            {
                handles.Add(named.Handle(Handle, out _));
            }

            if (ExtendedData == null)
            {
                return;
            }

            foreach (KeyValuePair<ulong, byte[]> block in ExtendedData)
            {
                handles.Add(block.Key);
                AddLayersOf(block.Value, handles);
            }
        }

        // The layers the values of extended data name, each value a byte of its kind (the DXF group less 1000) and then it,
        // as DwgObjectReader.ReadExtendedData reads them; a value of another kind ends the reading.
        private void AddLayersOf(byte[] values, HashSet<ulong> handles)
        {
            int at = 0;

            while (at < values.Length)
            {
                int kind = values[at++];
                int size;

                switch (kind)
                {
                    case 0 when Version >= 1021:
                        size = at + 1 < values.Length ? 2 + (2 * (values[at] | (values[at + 1] << 8))) : values.Length;
                        break;
                    case 0:
                        size = at + 1 < values.Length ? 3 + (values[at] | (values[at + 1] << 8)) : values.Length;
                        break;
                    case 2:
                        size = 1;
                        break;
                    case 3:
                    case 5:
                        size = 8;

                        if (kind == 3 && at + 8 <= values.Length)
                        {
                            ulong layer = 0;

                            for (int i = 0; i < 8; i++)
                            {
                                layer = (layer << 8) | values[at + i];
                            }

                            handles.Add(layer);
                        }

                        break;
                    case 4:
                        size = at < values.Length ? 1 + values[at] : 1;
                        break;
                    case 10:
                    case 11:
                    case 12:
                    case 13:
                        size = 24;
                        break;
                    case 40:
                    case 41:
                    case 42:
                        size = 8;
                        break;
                    case 70:
                        size = 2;
                        break;
                    case 71:
                        size = 4;
                        break;
                    default:
                        return;
                }

                at += size;
            }
        }

        /// <summary>
        /// Whether a file of <paramref name="version"/> holds the same bits. Its own version does, and AC1027 and AC1032 (R2013
        /// and R2018) between themselves. R2010 lays several classes out otherwise (ACDBPERSSUBENTMANAGER has 54 bits where
        /// R2013 has 28); the records of <c>vlax-ldata-put</c> are the same in R2010, R2013 and R2018, and cross among them.
        /// </summary>
        public bool IsWrittenIn(int version) =>
            Bytes != null
            && (
                version == Version
                || (version >= 1027 && Version >= 1027)
                || (Name == "VLO-VL_U" && version >= 1024 && Version >= 1024)
            );
    }

    /// <summary>
    /// What every entity carries, of one the reader does not decode: the table records it names as handles, so that one
    /// renamed stays with it, the rest as values, and its place in the block that owns it. An entity kept so is no part
    /// of the drawing in the memory: it is not drawn, listed or edited, and it goes where its block goes.
    /// </summary>
    internal sealed class DwgRawEntity
    {
        /// <summary>The handles of the entities of its block as they were read, in their order; shared by those of one block.</summary>
        public ulong[] Order;

        /// <summary>Where in <see cref="DwgRawObject.Bytes"/> the colour is, in bits, and how many.</summary>
        public int ColourAt,
            ColourBits;

        /// <summary>The handle of the layer, and of the colour of a book; 0 for no book.</summary>
        public ulong Layer,
            Book;

        /// <summary>The scale of the linetype.</summary>
        public double LinetypeScale;

        /// <summary>The two bits of the linetype, material and plot style, 3 where a handle follows, and that handle.</summary>
        public int LinetypeKind,
            MaterialKind,
            PlotStyleKind;

        /// <summary>The handles of the linetype, material and plot style; 0 where the bits give none.</summary>
        public ulong Linetype,
            Material,
            PlotStyle;

        /// <summary>The shadow flags, the visibility and the lineweight, as the file holds them.</summary>
        public int Shadow,
            Invisible,
            LineWeight;

        /// <summary>The proxy graphics; null for none.</summary>
        public byte[] Graphics;

        /// <summary>The SAB of the data store of an entity of R2013 or R2018 whose ACIS data are there; null otherwise.</summary>
        public byte[] Sab;

        /// <summary>A copy of these values on the layer of the handle <paramref name="layer"/>.</summary>
        public DwgRawEntity OnLayer(ulong layer)
        {
            var moved = (DwgRawEntity)MemberwiseClone();
            moved.Layer = layer;
            return moved;
        }
    }
}
