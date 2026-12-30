using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GeometryHelper.Dxf;

namespace GeometryHelper.Dwg
{
    /// <content>The objects that are neither entities nor tables: dictionaries, records of free data, layouts and the like.</content>
    internal sealed partial class DwgObjectWriter
    {
        private void WriteDictionary(bool withDefault)
        {
            DwgGroups dictionary = _record.Of("AcDbDictionary");
            bool hardOwner = dictionary.Int(280) != 0;
            var names = new List<string>();
            var handles = new List<ulong>();
            string name = null;

            foreach (KeyValuePair<int, string> group in dictionary.All)
            {
                if (group.Key == 3)
                {
                    name = group.Value;
                }
                else if ((group.Key == 350 || group.Key == 360) && name != null)
                {
                    ulong handle = DwgRecord.Hex(group.Value);

                    // An object kept as it was read has one owner: a copy of its dictionary does not name it.
                    if (
                        _written.Contains(handle)
                        && !(_drawing.Find(handle)?.Raw is DwgRawObject raw && raw.Owner != _record.Handle)
                    )
                    {
                        names.Add(name);
                        handles.Add(handle);
                    }

                    name = null;
                }
            }

            _data.BitLong(names.Count);
            _data.BitShort(dictionary.Int(281));
            _data.RawChar(hardOwner ? 1 : 0);

            for (int i = 0; i < names.Count; i++)
            {
                T(names[i]);
                H(2, handles[i]);
            }

            if (withDefault)
            {
                H(5, _record.Of("AcDbDictionaryWithDefault").Handle(340));
            }
        }

        private void WriteDictionaryVariable()
        {
            DwgGroups variable = _record.Of("DictionaryVariables");
            _data.RawChar(variable.Int(280));
            T(variable.Text(1));
        }

        private void WriteScale()
        {
            DwgGroups scale = _record.Of("AcDbScale");
            _data.BitShort(scale.Int(70));
            T(scale.Text(300));
            _data.BitDouble(scale.Double(140, 1.0));
            _data.BitDouble(scale.Double(141, 1.0));
            _data.Bit(scale.Int(290) != 0);
        }

        /// <summary>
        /// A MATERIAL, from the groups DXF gives where they differ from a new material's: its name and description, its
        /// colours and maps, and from R2007 its settings (the reader's <c>ReadMaterial</c> gives the defaults).
        /// </summary>
        private void WriteMaterial()
        {
            DwgGroups material = _record.Of("AcDbMaterial");
            T(material.Text(1));
            T(material.Text(2));
            WriteMaterialColour(material, 70, 40, 90);
            WriteMaterialColour(material, 71, 41, 91);
            WriteMaterialMap(material, 42, 72, 3, 73, 74, 75, 43);
            WriteMaterialColour(material, 76, 45, 92);
            WriteMaterialMap(material, 46, 77, 4, 78, 79, 170, 47);
            _data.BitDouble(material.Double(44, 0.5));
            WriteMaterialMap(material, 48, 171, 6, 172, 173, 174, 49);
            _data.BitDouble(material.Double(140, 1.0));
            WriteMaterialMap(material, 141, 175, 7, 176, 177, 178, 142);
            WriteMaterialMap(material, 143, 179, 8, 270, 271, 272, 144);
            _data.BitDouble(material.Double(145, 1.0));
            WriteMaterialMap(material, 146, 273, 9, 274, 275, 276, 147);

            // The settings of R2007 (the last six values) are not in a file of R2000 or R2004.
            if (R2007Plus)
            {
                _data.BitDouble(material.Double(148));
                _data.BitDouble(material.Double(149));
                _data.BitDouble(material.Double(468));
                _data.BitLong(material.Int(93));
                _data.BitLong(material.Int(94, 127));
                _data.BitLong(material.Int(282));
            }
        }

        private void WriteMaterialColour(DwgGroups material, int way, int factor, int colour)
        {
            int method = material.Int(way);
            _data.RawChar(method);
            _data.BitDouble(material.Double(factor, 1.0));

            if (method == 1)
            {
                _data.BitLong(material.Int(colour));
            }
        }

        private void WriteMaterialMap(
            DwgGroups material,
            int blend,
            int source,
            int file,
            int projection,
            int tiling,
            int transform,
            int matrix
        )
        {
            _data.BitDouble(material.Double(blend, 1.0));
            _data.RawChar(material.Int(projection, 2));
            _data.RawChar(material.Int(tiling, 1));
            _data.RawChar(material.Int(transform, 1));
            List<string> values = material.Each(matrix);

            for (int i = 0; i < 16; i++)
            {
                _data.BitDouble(
                    values.Count == 16 ? DwgRecord.Double(values[i])
                    : i % 5 == 0 ? 1.0
                    : 0.0
                );
            }

            int from = material.Int(source, source == 273 ? 0 : 1);
            _data.RawChar(from);

            if (from == 1)
            {
                T(material.Text(file));
            }
        }

        /// <summary>
        /// A VISUALSTYLE, its 58 properties given after their count (70 58), each a value and how it is applied (176); of the
        /// form of R2007 or R2010 the 28 it has and the 30 of its round trip record (or AutoCAD's defaults from
        /// <see cref="DxfVersionConverter.DefaultVisualStyleTail"/> where there is none) are put into that form first, as
        /// AutoCAD does when it saves the style as R2013 or later (<see cref="ListedProperties"/>).
        /// </summary>
        private void WriteVisualStyle()
        {
            if (!R2010Plus)
            {
                WriteVisualStyleOfR2007();
                return;
            }

            if (!R2013Plus)
            {
                WriteVisualStyleOfR2010();
                return;
            }

            DwgGroups style = _record.Of("AcDbVisualStyle");
            var groups = new List<KeyValuePair<int, string>>(style.All);
            bool isListed = IsListedVisualStyle(_record);
            DwgRecord roundTrip = isListed ? null : RoundTripOfVisualStyle(_record);
            T(style.Text(2));
            _data.BitLong(style.Int(70));
            _data.BitShort(!isListed ? 2 : style.Int(177, 3) - 1);
            _data.Bit(style.Int(291) != 0);
            int at = isListed ? groups.FindIndex(g => g.Key == 70 && g.Value.Trim() == "58") + 1 : 1;

            if (!isListed)
            {
                groups = ListedProperties(groups, roundTrip);
            }

            for (; at < groups.Count; at++)
            {
                int code = groups[at].Key;
                string value = groups[at].Value;

                switch (code)
                {
                    case 90:
                        _data.BitLong(DwgRecord.Int(value));
                        break;
                    case 40:
                        _data.BitDouble(DwgRecord.Double(value));
                        break;
                    case 62:
                        int index = DwgRecord.Int(value);
                        bool rgb = at + 1 < groups.Count && groups[at + 1].Key == 420;
                        _data.BitShort(0);
                        _data.BitLong(
                            rgb ? unchecked((int)0xC2000000) | (DwgRecord.Int(groups[at + 1].Value) & 0xFFFFFF)
                            : index == 257 ? unchecked((int)0xC8000000)
                            : index == 256 ? unchecked((int)0xC0000000)
                            : index == 0 ? unchecked((int)0xC1000000)
                            : unchecked((int)0xC3000000) | (index & 0xFF)
                        );
                        _data.RawChar(0);
                        break;
                    case 290:
                        _data.Bit(DwgRecord.Int(value) != 0);
                        break;
                    case 1:
                        T(value);
                        break;
                    case 176:
                        _data.BitShort(DwgRecord.Int(value));
                        break;
                }
            }
        }

        /// <summary>
        /// A colour of a visual style's property: its index (and in R2004 and later its true colour, the group 358 past the
        /// index's own, where the style gives one); 257, no colour, is the CMC with the flag byte 0xC8.
        /// </summary>
        private void WriteStyleColour(DwgGroups style, int code)
        {
            int index = style.Int(code, 7);
            int rgb = style.Has(code + 358) ? style.Int(code + 358) : -1;

            if (R2004Plus && index == 257 && rgb < 0)
            {
                _data.BitShort(0);
                _data.BitLong(unchecked((int)0xC8000000));
                _data.RawChar(0);
                return;
            }

            WriteColour(index, rgb);
        }

        /// <summary>
        /// A VISUALSTYLE of R2000, R2004 and R2007, each property in a place of its own as <c>ReadVisualStyle2007</c> reads
        /// them (the DXF of those versions gives them in groups of their own): the face's lighting, colour and mono colour, the
        /// edges and the display; the sign of the opacity and the specular level is as the DXF gives it.
        /// </summary>
        private void WriteVisualStyleOfR2007()
        {
            DwgGroups style = _record.Of("AcDbVisualStyle");
            T(style.Text(2));
            _data.BitLong(style.Int(70));
            _data.BitLong(style.Int(71));
            _data.BitLong(style.Int(72));
            _data.BitLong(style.Int(73));
            _data.BitDouble(style.Double(40));
            _data.BitDouble(style.Double(41));
            WriteStyleColour(style, 63);
            _data.BitLong(style.Int(90));
            _data.BitLong(style.Int(74));
            _data.BitLong(style.Int(91));
            WriteStyleColour(style, 64);
            WriteStyleColour(style, 65);
            _data.BitLong(style.Int(75));
            _data.BitDouble(style.Double(42));
            _data.BitLong(style.Int(92));
            WriteStyleColour(style, 66);
            _data.BitDouble(style.Double(43));
            _data.BitLong(style.Int(76));
            _data.BitLong(style.Int(77));
            _data.BitLong(style.Int(78));
            WriteStyleColour(style, 67);
            _data.BitLong(style.Int(79));
            _data.RawChar(style.Int(170));
            _data.BitLong(style.Int(171));
            _data.Bit(style.Int(290) != 0);
            _data.BitLong(style.Int(174));
            _data.BitLong(style.Int(175));
            _data.BitLong(style.Int(93));
            _data.BitLong((int)style.Double(44));
            _data.BitLong(style.Int(173));

            if (R2007Plus)
            {
                _data.BitDouble(style.Double(45));
            }

            _data.Bit(style.Int(291) != 0);
        }

        /// <summary>
        /// A VISUALSTYLE of R2010: its type, version and whether it is for AutoCAD's own use, then its 28 properties, each a
        /// value and how it is applied (176), in the order and kinds of <see cref="DwgObjectReader.VisualStyleKinds"/>.
        /// </summary>
        private void WriteVisualStyleOfR2010()
        {
            DwgGroups style = _record.Of("AcDbVisualStyle");
            T(style.Text(2));
            _data.BitLong(style.Int(70));
            _data.BitShort(style.Int(177, 2));
            _data.Bit(style.Int(291) != 0);
            var groups = new List<KeyValuePair<int, string>>(style.All);
            int[] codes = DwgObjectReader.VisualStyleCodes2010;

            for (int i = 0; i < codes.Length; i++)
            {
                int code = codes[i];

                switch (DwgObjectReader.VisualStyleKinds[i])
                {
                    case '9':
                        _data.BitLong(style.Int(code));
                        break;
                    case '4':
                        _data.BitDouble(style.Double(code));
                        break;
                    case '6':
                        WriteStyleColour(style, code);
                        break;
                    default:
                        _data.Bit(style.Int(code) != 0);
                        break;
                }

                // The 176 after the property: the nth of the style's own, in the order of the properties.
                int at = groups.FindIndex(g => g.Key == code);
                int next = at + 1;

                if (
                    at >= 0
                    && DwgObjectReader.VisualStyleKinds[i] == '6'
                    && next < groups.Count
                    && groups[next].Key == code + 358
                )
                {
                    next++;
                }

                _data.BitShort(
                    at >= 0 && next < groups.Count && groups[next].Key == 176 ? DwgRecord.Int(groups[next].Value) : 1
                );
            }
        }

        /// <summary>Whether a VISUALSTYLE is of the form of R2013 and later, its properties after their count (70 58).</summary>
        internal static bool IsListedVisualStyle(DwgRecord record) =>
            new List<KeyValuePair<int, string>>(record.Of("AcDbVisualStyle").All).Exists(g =>
                g.Key == 70 && g.Value.Trim() == "58"
            );

        /// <summary>
        /// The record of a VISUALSTYLE of the form of R2010 that carries the 30 properties R2013 added, the XRECORD
        /// <c>ACAD_XREC_ROUNDTRIP</c> of its extension dictionary, with their values and how each is applied
        /// (<c>RTVSPost2010Prop28</c> to <c>57</c> and their <c>Op</c>); null for a style of another form or with none.
        /// </summary>
        private DwgRecord RoundTripOfVisualStyle(DwgRecord style)
        {
            if (style.Type != "VISUALSTYLE" || IsListedVisualStyle(style))
            {
                return null;
            }

            DwgRecord record = FindExtensionDictionaryEntry(style, "ACAD_XREC_ROUNDTRIP");
            return
                record != null
                && record.Type == "XRECORD"
                && record.Body.Exists(g => g.Value.Trim() == "RTVSPost2010Prop28")
                ? record
                : null;
        }

        /// <summary>
        /// Whether a record is what AutoCAD takes into the visual style when it saves it as R2013 or later: the extension
        /// dictionary of a style of R2010 and its round trip record, which hold the properties R2013 added.
        /// </summary>
        public bool IsRoundTripOfVisualStyle(DwgRecord record) =>
            IsRoundTripRecord(record, owner => RoundTripOfVisualStyle(owner) != null);

        /// <summary>
        /// The properties of a VISUALSTYLE of R2007 or R2010 as the style of R2013 lists them: after their count (70 58)
        /// the 28 it has, each in the group of its kind and followed by how it is applied (176), then the 30 of its round
        /// trip record or, where there is none, AutoCAD 2021's defaults from
        /// <see cref="DxfVersionConverter.DefaultVisualStyleTail"/>.
        /// </summary>
        private static List<KeyValuePair<int, string>> ListedProperties(
            List<KeyValuePair<int, string>> older,
            DwgRecord roundTrip
        )
        {
            var listed = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(70, "58") };
            int[] codes = DwgObjectReader.VisualStyleCodes2010;
            bool applied = older.Exists(g => g.Key == 176);

            // The round trip record: each property after the name RTVSPost2010Prop<number>, in the group of its kind (a colour
            // as its index and its true colour, which is given where it is nought or more), and its Op after RTVSPost2010PropOp.
            Dictionary<string, List<KeyValuePair<int, string>>> saved = null;

            if (roundTrip != null)
            {
                saved = new Dictionary<string, List<KeyValuePair<int, string>>>(StringComparer.Ordinal);
                List<KeyValuePair<int, string>> current = null;

                foreach (KeyValuePair<int, string> group in roundTrip.Of("AcDbXrecord").All)
                {
                    if (group.Key == 102)
                    {
                        current = new List<KeyValuePair<int, string>>();
                        saved[group.Value.Trim()] = current;
                    }
                    else if (current != null)
                    {
                        current.Add(group);
                    }
                }
            }

            for (int i = 0; i < codes.Length; i++)
            {
                int at = older.FindIndex(g => g.Key == codes[i]);
                int next = at + 1;
                char kind = DwgObjectReader.VisualStyleKinds[i];
                string value = at < 0 ? (kind == '6' ? "7" : "0") : older[at].Value;

                // A style of R2007 and before gives the opacity and the specular gloss it does not apply (40 and 41) as negative.
                if (
                    (codes[i] == 40 || codes[i] == 41)
                    && !applied
                    && value.TrimStart().StartsWith("-", StringComparison.Ordinal)
                )
                {
                    value = value.Trim().Substring(1);
                }

                if (kind == '6')
                {
                    listed.Add(new KeyValuePair<int, string>(62, value));

                    if (at >= 0 && next < older.Count && older[next].Key == codes[i] + 358)
                    {
                        listed.Add(new KeyValuePair<int, string>(420, older[next].Value));
                        next++;
                    }
                }
                else
                {
                    listed.Add(
                        new KeyValuePair<int, string>(
                            kind == '9' ? 90
                                : kind == '4' ? 40
                                : kind == '2' ? 290
                                : 1,
                            value
                        )
                    );
                }

                // How it is applied: after the property in a style of R2010, else in the round trip record as RTVSPropertyOp<i>.
                listed.Add(
                    new KeyValuePair<int, string>(
                        176,
                        applied
                            ? at >= 0 && next < older.Count && older[next].Key == 176
                                ? older[next].Value
                                : "1"
                            : saved != null
                                ? Saved(saved, "RTVSPropertyOp" + i.ToString(CultureInfo.InvariantCulture), 70, "1")
                                : "1"
                    )
                );
            }

            if (saved == null)
            {
                listed.AddRange(DxfVersionConverter.DefaultVisualStyleTail());
                return listed;
            }

            for (int i = codes.Length; i < DwgObjectReader.VisualStyleKinds.Length; i++)
            {
                string number = i.ToString(CultureInfo.InvariantCulture);
                string name = "RTVSPost2010Prop" + number;
                char kind = DwgObjectReader.VisualStyleKinds[i];

                if (kind == '6')
                {
                    listed.Add(new KeyValuePair<int, string>(62, Saved(saved, name + "ColorIndex", 90, "256")));
                    string rgb = Saved(saved, name + "ColorRGB", 90, "-1");

                    if (DwgRecord.Int(rgb) >= 0)
                    {
                        listed.Add(new KeyValuePair<int, string>(420, rgb));
                    }
                }
                else
                {
                    listed.Add(
                        kind == '9' ? new KeyValuePair<int, string>(90, Saved(saved, name, 90, "0"))
                        : kind == '4' ? new KeyValuePair<int, string>(40, Saved(saved, name, 140, "0"))
                        : kind == '2' ? new KeyValuePair<int, string>(290, Saved(saved, name, 280, "0"))
                        : new KeyValuePair<int, string>(1, Saved(saved, name, 1, string.Empty))
                    );
                }

                listed.Add(new KeyValuePair<int, string>(176, Saved(saved, "RTVSPost2010PropOp" + number, 70, "1")));
            }

            return listed;
        }

        /// <summary>The first value of <paramref name="code"/> among the groups saved under <paramref name="name"/>; <paramref name="otherwise"/> where there is none.</summary>
        private static string Saved(
            Dictionary<string, List<KeyValuePair<int, string>>> saved,
            string name,
            int code,
            string otherwise
        )
        {
            return saved.TryGetValue(name, out List<KeyValuePair<int, string>> groups)
                ? groups.Find(g => g.Key == code).Value ?? otherwise
                : otherwise;
        }

        private void WriteGroup()
        {
            DwgGroups group = _record.Of("AcDbGroup");
            T(group.Text(300));
            _data.BitShort(group.Int(70));
            _data.BitShort(group.Int(71, 1));
            List<ulong> members = group
                .Each(340)
                .ConvertAll(DwgRecord.Hex)
                .FindAll(handle => _written.Contains(handle));
            _data.BitLong(members.Count);

            foreach (ulong member in members)
            {
                H(5, member);
            }
        }

        private void WriteMLineStyle()
        {
            DwgGroups style = _record.Of("AcDbMlineStyle");
            int dxf = style.Int(70);
            int flags =
                ((dxf & 2) != 0 ? 1 : 0)
                | ((dxf & 1) != 0 ? 2 : 0)
                | (dxf & 16)
                | ((dxf & 64) != 0 ? 32 : 0)
                | ((dxf & 32) != 0 ? 64 : 0)
                | (dxf & 256)
                | ((dxf & 1024) != 0 ? 512 : 0)
                | ((dxf & 512) != 0 ? 1024 : 0);
            T(style.Text(2));
            T(style.Text(3));
            _data.BitShort(flags);

            // The groups before the first element: the fill colour, the angles, the count; then each element from its 49.
            var head = new List<KeyValuePair<int, string>>();
            var elements = new List<List<KeyValuePair<int, string>>>();

            foreach (KeyValuePair<int, string> group in style.All)
            {
                if (group.Key == 49)
                {
                    elements.Add(new List<KeyValuePair<int, string>>());
                }

                (elements.Count > 0 ? elements[elements.Count - 1] : head).Add(group);
            }

            DwgGroups top = new DwgGroups(head, null);
            WriteColour(top.Int(62, 256), top.Has(420) ? top.Int(420) : -1);
            _data.BitDouble(Radians(top.Double(51, 90.0)));
            _data.BitDouble(Radians(top.Double(52, 90.0)));
            int elementCount = Math.Min(elements.Count, 255);

            if (elements.Count > 255)
            {
                WarnTruncated("element count", elements.Count, 255);
            }
            _data.RawChar(elementCount);

            for (int e = 0; e < elementCount; e++)
            {
                List<KeyValuePair<int, string>> element = elements[e];
                var one = new DwgGroups(element, null);
                _data.BitDouble(one.Double(49));
                WriteColour(one.Int(62, 256), one.Has(420) ? one.Int(420) : -1);
                string linetype = one.Text(6, "BYLAYER").Trim();

                if (R2018Plus)
                {
                    H(5, _drawing.HandleOf("LTYPE", linetype));
                }
                else if (
                    linetype.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase)
                    || linetype.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase)
                )
                {
                    _data.BitShort(linetype.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase) ? 32766 : 32767);
                }
                else
                {
                    // Before R2018 a linetype is its place among the records of the table after ByBlock and ByLayer.
                    DwgRecord table = _drawing.Table("LTYPE");
                    int index = 0;
                    int place = 0;

                    foreach (DwgRecord record in table?.Records ?? new List<DwgRecord>())
                    {
                        string recordName = record.Of(null).Text(2).Trim();

                        if (
                            recordName.Equals("ByBlock", StringComparison.OrdinalIgnoreCase)
                            || recordName.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)
                        )
                        {
                            continue;
                        }

                        if (recordName.Equals(linetype, StringComparison.OrdinalIgnoreCase))
                        {
                            place = index;
                        }

                        index++;
                    }

                    _data.BitShort(place);
                }
            }
        }

        /// <summary>
        /// The data of an XRECORD: its groups one after another, each its code as a short and a value whose form the code
        /// decides, the way a binary DXF file writes them; then the cloning flag.
        /// </summary>
        private void WriteXRecord()
        {
            List<KeyValuePair<int, string>> body = _record.Body;
            int start = body.FindIndex(group => group.Key == 100 && group.Value.Trim() == "AcDbXrecord");
            int cloning = 1;
            start = start < 0 ? 0 : start + 1;

            if (start < body.Count && body[start].Key == 280)
            {
                cloning = DwgRecord.Int(body[start].Value);
                start++;
            }

            var values = new System.IO.MemoryStream();

            for (int i = start; i < body.Count; i++)
            {
                int code = body[i].Key;
                string value = body[i].Value;
                var bytes = new List<byte> { (byte)code, (byte)(code >> 8) };

                if ((code >= 310 && code <= 319) || code == 1004)
                {
                    byte[] chunk = Unhex(value);
                    int chunkLen = Math.Min(chunk.Length, 255);

                    if (chunk.Length > 255)
                    {
                        WarnTruncated("binary chunk length", chunk.Length, 255);
                    }
                    bytes.Add((byte)chunkLen);

                    for (int k = 0; k < chunkLen; k++)
                    {
                        bytes.Add(chunk[k]);
                    }
                }
                else if (
                    (code >= 0 && code <= 9)
                    || (code >= 100 && code <= 105)
                    || (code >= 300 && code <= 309)
                    || (code >= 410 && code <= 419)
                    || (code >= 430 && code <= 439)
                    || (code >= 470 && code <= 479)
                    || (code >= 1000 && code <= 1003)
                )
                {
                    string unescaped = DxfReader.Carets(value);

                    if (R2007Plus)
                    {
                        string text = unescaped;

                        if (text.Length > ushort.MaxValue)
                        {
                            WarnTruncated("string length", text.Length, ushort.MaxValue);
                            text = text.Substring(0, ushort.MaxValue);
                        }

                        bytes.Add((byte)text.Length);
                        bytes.Add((byte)(text.Length >> 8));
                        bytes.AddRange(Encoding.Unicode.GetBytes(text));
                    }
                    else
                    {
                        byte[] encoded = _drawing.PageBytes(unescaped);
                        int len = Math.Min(encoded.Length, ushort.MaxValue);

                        if (encoded.Length > ushort.MaxValue)
                        {
                            WarnTruncated("string length", encoded.Length, ushort.MaxValue);
                        }

                        bytes.Add((byte)len);
                        bytes.Add((byte)(len >> 8));
                        bytes.Add((byte)DwgFileWriter.CodePageNumber(_drawing.CodePage));

                        for (int k = 0; k < len; k++)
                        {
                            bytes.Add(encoded[k]);
                        }
                    }
                }
                else if (
                    (code >= 10 && code <= 19)
                    || (code >= 110 && code <= 119)
                    || (code >= 210 && code <= 219)
                    || (code >= 1010 && code <= 1019)
                )
                {
                    double x = DwgRecord.Double(value);
                    double y =
                        i + 1 < body.Count && body[i + 1].Key == code + 10 ? DwgRecord.Double(body[++i].Value) : 0.0;
                    double z =
                        i + 1 < body.Count && body[i + 1].Key == code + 20 ? DwgRecord.Double(body[++i].Value) : 0.0;
                    bytes.AddRange(BitConverter.GetBytes(x));
                    bytes.AddRange(BitConverter.GetBytes(y));
                    bytes.AddRange(BitConverter.GetBytes(z));
                }
                else if (
                    (code >= 40 && code <= 59)
                    || (code >= 140 && code <= 149)
                    || (code >= 460 && code <= 469)
                    || (code >= 1040 && code <= 1059)
                )
                {
                    // An angle is radians in a DWG and degrees in a DXF.
                    double number = DwgRecord.Double(value);
                    bytes.AddRange(BitConverter.GetBytes(code >= 50 && code <= 59 ? Radians(number) : number));
                }
                else if (
                    (code >= 60 && code <= 79)
                    || (code >= 170 && code <= 179)
                    || (code >= 270 && code <= 279)
                    || (code >= 370 && code <= 389)
                    || (code >= 400 && code <= 409)
                    || (code >= 1060 && code <= 1070)
                )
                {
                    bytes.AddRange(BitConverter.GetBytes((short)DwgRecord.Int(value)));
                }
                else if (
                    (code >= 90 && code <= 99)
                    || (code >= 420 && code <= 429)
                    || (code >= 440 && code <= 459)
                    || code == 1071
                )
                {
                    bytes.AddRange(BitConverter.GetBytes(DwgRecord.Int(value)));
                }
                else if (code >= 160 && code <= 169)
                {
                    long.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long wide);
                    bytes.AddRange(BitConverter.GetBytes(wide));
                }
                else if (code >= 280 && code <= 299)
                {
                    bytes.Add((byte)DwgRecord.Int(value));
                }
                else if ((code >= 320 && code <= 369) || (code >= 390 && code <= 399) || (code >= 1005 && code <= 1009))
                {
                    ulong handle = DwgRecord.Hex(value);
                    bytes.AddRange(BitConverter.GetBytes(_written.Contains(handle) ? handle : 0));
                }
                else
                {
                    continue;
                }

                values.Write(bytes.ToArray(), 0, bytes.Count);
            }

            byte[] data = values.ToArray();
            _data.BitLong(data.Length);
            _data.Bytes(data);
            _data.BitShort(cloning);
        }

        /// <summary>Writes a PLOTSETTINGS, a named page setup: the page setup part of a LAYOUT alone.</summary>
        private void WritePlotSettings() => WritePlotPart(_record.Of("AcDbPlotSettings"));

        /// <summary>Writes the part of a LAYOUT or a PLOTSETTINGS that is the page setup, its data and its handles.</summary>
        private void WritePlotPart(DwgGroups plot)
        {
            T(plot.Text(1));
            T(plot.Text(2));
            _data.BitShort(plot.Int(70));

            for (int i = 0; i < 4; i++)
            {
                _data.BitDouble(plot.Double(40 + i));
            }

            _data.BitDouble(plot.Double(44));
            _data.BitDouble(plot.Double(45));
            T(plot.Text(4));
            _data.BitDouble(plot.Double(46));
            _data.BitDouble(plot.Double(47));
            _data.BitShort(plot.Int(72));
            _data.BitShort(plot.Int(73));
            _data.BitShort(plot.Int(74));
            _data.BitDouble(plot.Double(48));
            _data.BitDouble(plot.Double(49));
            _data.BitDouble(plot.Double(140));
            _data.BitDouble(plot.Double(141));

            if (!R2004Plus)
            {
                T(plot.Text(6));
            }

            _data.BitDouble(plot.Double(142, 1.0));
            _data.BitDouble(plot.Double(143, 1.0));
            T(plot.Text(7));
            _data.BitShort(plot.Int(75));
            _data.BitDouble(plot.Double(147, 1.0));
            _data.BitDouble(plot.Double(148));
            _data.BitDouble(plot.Double(149));

            if (R2004Plus)
            {
                _data.BitShort(plot.Int(76));
                _data.BitShort(plot.Int(77, 2));
                _data.BitShort(plot.Int(78, 300));
                H(5, _drawing.HandleOf("VIEW", plot.Text(6)));
            }

            if (R2007Plus)
            {
                H(4, plot.Handle(333));
            }
        }

        private void WriteLayout()
        {
            DwgGroups layout = _record.Of("AcDbLayout");
            WritePlotPart(_record.Of("AcDbPlotSettings"));
            T(layout.Text(1));
            _data.BitLong(layout.Int(71));
            _data.BitShort(layout.Int(70));
            _data.Point3(layout.Point(13));
            _data.RawPoint2(layout.Point(10));
            _data.RawPoint2(layout.Point(11));
            _data.Point3(layout.Point(12));
            _data.Point3(layout.Point(16, 1));
            _data.Point3(layout.Point(17, 0, 1));
            _data.BitDouble(layout.Double(146));
            _data.BitShort(layout.Int(76));
            _data.Point3(layout.Point(14));
            _data.Point3(layout.Point(15));
            ulong block = layout.Handle(330);
            // A layout lists its viewports once one of them has been active (331), or where one has a number (69 over 0), as
            // the viewports of a file of R2000 are given a header for it; AutoCAD's layouts that never were list none.
            List<DwgRecord> viewports = R2004Plus ? ViewportsOf(block) : new List<DwgRecord>();

            if (!layout.Has(331) && !viewports.Exists(viewport => viewport.Of("AcDbViewport").Int(69) > 0))
            {
                viewports.Clear();
            }

            if (R2004Plus)
            {
                _data.BitLong(viewports.Count);
            }

            H(4, block);
            H(4, layout.Handle(331));

            // The base UCS and the named UCS, which no DXF group names, from R2000 on.
            H(5, 0);
            H(5, 0);

            if (R2004Plus)
            {
                foreach (DwgRecord viewport in viewports)
                {
                    H(4, viewport.Handle);
                }
            }
        }

        /// <summary>The written viewports a layout's block owns, by their number (group 69), then by handle.</summary>
        private List<DwgRecord> ViewportsOf(ulong block)
        {
            List<DwgRecord> viewports = OwnedBy(block).FindAll(entity => entity.Type == "VIEWPORT");
            viewports.Sort(
                (a, b) =>
                {
                    int byNumber = a.Of("AcDbViewport").Int(69).CompareTo(b.Of("AcDbViewport").Int(69));
                    return byNumber != 0 ? byNumber : a.Handle.CompareTo(b.Handle);
                }
            );
            return viewports;
        }

        /// <summary>
        /// Writes a BREAKDATA object (AcDbBreakData) with its embedded AcDbBreakPointRef entries: flags, target handle,
        /// count, and for each break point reference an embedded AcDbObject header followed by its type, index, gsMarker,
        /// two 3D points, entity path handles, subent type, subent index and trailing count.
        /// </summary>
        private void WriteBreakData()
        {
            DwgGroups head = _record.Of("AcDbBreakData");
            _data.BitShort(head.Int(70));
            H(4, head.Handle(330));
            var refs = new List<List<KeyValuePair<int, string>>>();
            List<KeyValuePair<int, string>> current = null;

            foreach (KeyValuePair<int, string> group in _record.Body)
            {
                if (group.Key == 100)
                {
                    if (group.Value.Trim() == "AcDbBreakPointRef")
                    {
                        current = new List<KeyValuePair<int, string>>();
                        refs.Add(current);
                    }
                    else
                    {
                        current = null;
                    }

                    continue;
                }

                current?.Add(group);
            }

            _data.BitLong(refs.Count);

            foreach (List<KeyValuePair<int, string>> groups in refs)
            {
                var r = new DwgGroups(groups, null);
                // Embedded AcDbObject header of AcDbBreakPointRef.
                _data.BitLong(0);

                if (R2004Plus)
                {
                    _data.Bit(true);
                }

                if (R2013Plus)
                {
                    _data.Bit(false);
                }

                H(4, 0);

                if (!R2004Plus)
                {
                    H(3, 0);
                }

                _data.BitShort(r.Int(71));
                _data.BitShort(r.Int(72));
                _data.BitLong(r.Int(91, -1));
                _data.Point3(r.Point(10));
                _data.Point3(r.Point(11));
                List<ulong> ids = WrittenHandles(r, 331);
                _data.BitLong(ids.Count);

                foreach (ulong id in ids)
                {
                    H(4, id);
                }

                _data.BitLong(r.Int(73));
                _data.BitLong(r.Int(92));
                _data.BitLong(0);
            }
        }

        private void WriteObjectContextHeader(DwgGroups ctx)
        {
            _data.BitShort(ctx.Int(70, 4));
            _data.Bit(ctx.Int(290) != 0);
        }

        private void WriteAnnotScaleContextHeader(DwgGroups ctx, DwgGroups annot)
        {
            WriteObjectContextHeader(ctx);
            H(5, annot.Handle(340));
        }

        /// <summary>
        /// Writes an ACDB_TEXTOBJECTCONTEXTDATA_CLASS object: context version (70), isDefault (290), scale
        /// soft-pointer handle (340), horizontal mode (70), rotation in radians (50), and insertion/alignment 2RD points.
        /// </summary>
        private void WriteTextObjectContextData() =>
            WriteTextObjectContextData(
                _record.Of("AcDbObjectContextData"),
                _record.Of("AcDbAnnotScaleObjectContextData")
            );

        private void WriteTextObjectContextData(DwgGroups ctx, DwgGroups annot)
        {
            WriteAnnotScaleContextHeader(ctx, annot);
            _data.BitShort(annot.Int(70));
            _data.BitDouble(Radians(annot.Double(50)));
            _data.RawPoint2(annot.Point(10));
            _data.RawPoint2(annot.Point(11));
        }

        private void WriteMTextObjectContextData() =>
            WriteMTextObjectContextData(
                _record.Of("AcDbObjectContextData"),
                _record.Of("AcDbAnnotScaleObjectContextData")
            );

        private void WriteMTextObjectContextData(DwgGroups ctx, DwgGroups annot)
        {
            WriteAnnotScaleContextHeader(ctx, annot);
            _data.BitShort(annot.Int(70, 1));
            _data.Point3(annot.Point(10, 1.0, 0.0, 0.0));
            _data.Point3(annot.Point(11));
            _data.BitDouble(annot.Double(40));
            _data.BitDouble(annot.Double(41));
            _data.BitDouble(annot.Double(42));
            _data.BitDouble(annot.Double(43));
            int columnType = annot.Int(71);
            _data.BitShort(columnType);

            if (columnType != 0)
            {
                bool autoHeight = annot.Int(73) != 0;
                List<string> heights = columnType == 2 && !autoHeight ? annot.Each(46) : null;
                int columnCount = annot.Int(72);

                if (columnCount == 0 && heights != null && heights.Count > 0)
                {
                    columnCount = heights.Count;
                }

                _data.BitLong(columnCount);
                _data.BitDouble(annot.Double(44));
                _data.BitDouble(annot.Double(45));
                _data.Bit(autoHeight);
                _data.Bit(annot.Int(74) != 0);

                if (heights != null)
                {
                    for (int i = 0; i < columnCount; i++)
                    {
                        _data.BitDouble(i < heights.Count ? DwgRecord.Double(heights[i]) : 0.0);
                    }
                }
            }
        }

        private void WriteMTextAttributeObjectContextData()
        {
            int embeddedAt = _record.Body.FindIndex(g => g.Key == 101 && g.Value.Trim() == "Embedded Object");
            List<KeyValuePair<int, string>> outer =
                embeddedAt < 0 ? _record.Body : _record.Body.GetRange(0, embeddedAt);
            DwgGroups ctx = new DwgGroups(outer, "AcDbObjectContextData");
            DwgGroups annot = new DwgGroups(outer, "AcDbAnnotScaleObjectContextData");
            WriteTextObjectContextData(ctx, annot);
            bool hasMText = embeddedAt >= 0 || annot.Int(290) != 0;
            _data.Bit(hasMText);

            if (!hasMText)
            {
                return;
            }

            // Embedded AcDbMTextObjectContextData carries a non-entity object header before its own context fields.
            _data.BitLong(0);

            if (R2004Plus)
            {
                _data.Bit(true);
            }

            if (R2013Plus)
            {
                _data.Bit(false);
            }

            H(4, 0);

            if (!R2004Plus)
            {
                H(3, 0);
            }

            List<KeyValuePair<int, string>> embedded =
                embeddedAt < 0
                    ? new List<KeyValuePair<int, string>>(0)
                    : _record.Body.GetRange(embeddedAt + 1, _record.Body.Count - embeddedAt - 1);
            WriteMTextObjectContextData(
                new DwgGroups(embedded, "AcDbObjectContextData"),
                new DwgGroups(embedded, "AcDbAnnotScaleObjectContextData")
            );
        }

        private void WriteBlockReferenceObjectContextData()
        {
            DwgGroups annot = _record.Of("AcDbAnnotScaleObjectContextData");
            WriteAnnotScaleContextHeader(_record.Of("AcDbObjectContextData"), annot);
            _data.BitDouble(Radians(annot.Double(50)));
            _data.Point3(annot.Point(10));
            _data.Point3(new[] { annot.Double(41, 1.0), annot.Double(42, 1.0), annot.Double(43, 1.0) });
        }

        private void WriteHatchScaleObjectContextData()
        {
            WriteAnnotScaleContextHeader(
                _record.Of("AcDbObjectContextData"),
                _record.Of("AcDbAnnotScaleObjectContextData")
            );
            var hatch = new Cursor(_record.Of("AcDbHatchObjectContextData"));
            int lines = hatch.Count(78);
            _data.BitLong(lines);

            for (int i = 0; i < lines; i++)
            {
                _data.BitDouble(Radians(hatch.Double(53)));
                _data.BitDouble(hatch.Double(43));
                _data.BitDouble(hatch.Double(44));
                _data.BitDouble(hatch.Double(45));
                _data.BitDouble(hatch.Double(46));
                int dashes = hatch.Count(79);
                _data.BitLong(dashes);

                for (int j = 0; j < dashes; j++)
                {
                    _data.BitDouble(hatch.Double(49));
                }
            }

            _data.BitDouble(hatch.Double(40, 1.0));
            _data.Point3(hatch.Point(10));
            int loops = hatch.Count(90);
            _data.BitLong(loops);

            for (int i = 0; i < loops; i++)
            {
                _data.BitLong(hatch.Int(90));
                _data.Bit(hatch.Int(290) != 0);
            }
        }

        private void WriteHatchViewObjectContextData()
        {
            WriteHatchScaleObjectContextData();
            DwgGroups view = _record.Of("AcDbHatchViewContextData");
            H(4, view.Handle(330));
            _data.Point3(view.Point(10, 0.0, 0.0, 1.0));
            _data.BitDouble(Radians(view.Double(51)));
            _data.Bit(view.Int(290) != 0);
        }

        private void WriteMLeaderObjectContextData()
        {
            WriteObjectContextHeader(_record.Of("AcDbObjectContextData"));
            var groups = new List<KeyValuePair<int, string>>(_record.Of("AcDbAnnotScaleObjectContextData").All);
            int scaleIndex = groups.FindIndex(g => g.Key == 340);
            ulong scale = 0;

            if (scaleIndex >= 0)
            {
                scale = DwgRecord.Hex(groups[scaleIndex].Value);
                groups.RemoveAt(scaleIndex);
            }

            H(5, scale);
            var context = new List<KeyValuePair<int, string>>();
            var leaders = new List<List<KeyValuePair<int, string>>>();
            ExtractLeaderRoots(groups, 0, groups.Count, context, leaders);
            WriteMultiLeaderContext(new Cursor(context), leaders);
        }

        private void WriteLeaderObjectContextData()
        {
            WriteObjectContextHeader(_record.Of("AcDbObjectContextData"));
            var leader = new Cursor(_record.Of("AcDbAnnotScaleObjectContextData"));
            H(5, leader.Handle(340));
            leader.Int(70);
            var vertices = new List<double[]>();

            while (leader.At(10))
            {
                vertices.Add(leader.Point(10));
            }

            _data.BitLong(vertices.Count);

            foreach (double[] vertex in vertices)
            {
                _data.Point3(vertex);
            }

            _data.Point3(leader.At(11) ? leader.Point(11) : new[] { 1.0, 0.0, 0.0 });
            _data.Bit(leader.Int(290) != 0);
            _data.Point3(leader.Point(12));
            _data.Point3(leader.Point(13));
        }

        /// <summary>
        /// Writes an ACDB_FCFOBJECTCONTEXTDATA_CLASS object: the context header, then the point of the frame (10) and
        /// the way its text runs (11) at the scale.
        /// </summary>
        private void WriteFcfObjectContextData()
        {
            DwgGroups annot = _record.Of("AcDbAnnotScaleObjectContextData");
            WriteAnnotScaleContextHeader(_record.Of("AcDbObjectContextData"), annot);
            _data.Point3(annot.Point(10));
            _data.Point3(annot.Point(11));
        }

        private void WriteAlignedDimensionObjectContextData() =>
            WriteDimensionObjectContextData(null, 0, "AcDbAlignedDimensionObjectContextData", 1);

        private void WriteRadialDimensionObjectContextData() =>
            WriteDimensionObjectContextData(null, 0, "AcDbRadialDimensionObjectContextData", 1);

        private void WriteDiametricDimensionObjectContextData() =>
            WriteDimensionObjectContextData(null, 0, "AcDbDiametricDimensionObjectContextData", 2);

        private void WriteAngularDimensionObjectContextData() =>
            WriteDimensionObjectContextData(null, 0, "AcDbAngularDimensionObjectContextData", 1);

        private void WriteOrdinateDimensionObjectContextData() =>
            WriteDimensionObjectContextData(null, 0, "AcDbOrdinateDimensionObjectContextData", 2);

        private void WriteRadialDimensionLargeObjectContextData() =>
            WriteDimensionObjectContextData(
                "AcDbRadialDimensionObjectContextData",
                1,
                "AcDbRadialDimensionLargeObjectContextData",
                2
            );

        private void WriteDimensionObjectContextData(
            string beforeSubclass,
            int beforePoints,
            string subclass,
            int points
        )
        {
            WriteAnnotScaleContextHeader(
                _record.Of("AcDbObjectContextData"),
                _record.Of("AcDbAnnotScaleObjectContextData")
            );
            DwgGroups dim = _record.Of("AcDbDimensionObjectContextData");
            H(5, _drawing.HandleOf("BLOCK_RECORD", dim.Text(2)));
            _data.RawPoint2(dim.Point(10));
            _data.Bit(dim.Int(294, 1) != 0);
            _data.BitDouble(dim.Double(140));
            _data.Bit(dim.Int(293) != 0);
            _data.Bit(dim.Int(298) != 0);
            _data.Bit(dim.Int(291) != 0);
            _data.Bit(dim.Int(70) != 0);
            _data.Bit(dim.Int(292) != 0);
            _data.Bit(dim.Int(71) != 0);
            _data.RawChar(dim.Int(280));
            _data.Bit(dim.Int(295) != 0);
            _data.Bit(dim.Int(296) != 0);
            _data.Bit(dim.Int(297) != 0);

            int code = 11;

            if (beforeSubclass != null)
            {
                DwgGroups before = _record.Of(beforeSubclass);

                for (int i = 0; i < beforePoints; i++)
                {
                    _data.Point3(before.Point(code++));
                }
            }

            DwgGroups sub = _record.Of(subclass);

            for (int i = 0; i < points; i++)
            {
                _data.Point3(sub.Point(code++));
            }
        }

        /// <summary>
        /// Writes a DIMASSOC object (AcDbDimAssoc): dimension handle, associativity bitmask (90), trans-space flag (70),
        /// rotated dimension type (71), and one AcDbOsnapPointRef per set bit in bits 0..3.
        /// </summary>
        private void WriteDimAssoc()
        {
            DwgGroups head = _record.Of("AcDbDimAssoc");
            H(4, head.Handle(330));
            var refs = new List<List<KeyValuePair<int, string>>>();
            int assocFlag = TiedPoints(head, _written, refs);
            _data.BitLong(assocFlag);
            _data.Bit(head.Int(70) != 0);
            _data.RawChar(head.Int(71));

            int index = 0;

            for (int bit = 0; bit < 4; bit++)
            {
                if (((assocFlag >> bit) & 1) != 0)
                {
                    WriteOsnapPointRef(refs, ref index);
                }
            }
        }

        /// <summary>
        /// The bits of the points of a DIMASSOC to be written, and their references added to <paramref name="kept"/>: a point
        /// that names an object not written is left out, and so is one with a last point that does.
        /// </summary>
        internal static int TiedPoints(
            DwgGroups head,
            HashSet<ulong> objects,
            List<List<KeyValuePair<int, string>>> kept
        )
        {
            bool IsWritten(string handle) => objects.Contains(DwgRecord.Hex(handle));

            var refs = new List<List<KeyValuePair<int, string>>>();
            List<KeyValuePair<int, string>> current = null;

            foreach (KeyValuePair<int, string> group in head.All)
            {
                if (group.Key == 1)
                {
                    current = new List<KeyValuePair<int, string>> { group };
                    refs.Add(current);
                }
                else
                {
                    current?.Add(group);
                }
            }

            int flags = head.Int(90);
            int written = 0;
            int index = 0;

            for (int bit = 0; bit < 4; bit++)
            {
                if (((flags >> bit) & 1) == 0)
                {
                    continue;
                }

                int from = index;
                bool whole = index < refs.Count;

                for (bool more = true; more && index < refs.Count; index++)
                {
                    var r = new DwgGroups(refs[index], null);
                    whole &= new List<string>(r.Each(331)).TrueForAll(IsWritten);
                    whole &= new List<string>(r.Each(332)).TrueForAll(IsWritten);
                    more = r.Int(75) != 0;
                }

                if (whole)
                {
                    kept.AddRange(refs.GetRange(from, index - from));
                    written |= 1 << bit;
                }
            }

            return written;
        }

        private void WriteOsnapPointRef(List<List<KeyValuePair<int, string>>> refs, ref int index)
        {
            DwgGroups r =
                index < refs.Count
                    ? new DwgGroups(refs[index++], null)
                    : new DwgGroups(new List<KeyValuePair<int, string>>(), null);
            string className = r.Text(1);
            T(className.Length > 0 ? className : "AcDbOsnapPointRef");
            int osnapType = r.Int(72);
            _data.RawChar(osnapType);
            List<ulong> mainIds = WrittenHandles(r, 331);
            _data.BitLong(mainIds.Count);

            foreach (ulong id in mainIds)
            {
                H(4, id);
            }

            _data.BitLong(r.Int(73));
            _data.BitLong(r.Int(91));
            List<string> xrefIds = r.Each(301);
            _data.BitLong(xrefIds.Count);

            foreach (string id in xrefIds)
            {
                T(id.Trim());
            }

            _data.BitDouble(r.Double(40));
            _data.Point3(r.Point(10));

            // Intersection (6) and ApparentIntersection (11) carry a second intersection object; Insertion (7) does not.
            if (osnapType == 6 || osnapType == 11)
            {
                List<ulong> intIds = WrittenHandles(r, 332);
                _data.BitLong(intIds.Count);

                foreach (ulong id in intIds)
                {
                    H(4, id);
                }

                _data.BitLong(r.Int(74));
                _data.BitLong(r.Int(92));
                List<string> intXrefIds = r.Each(302);
                _data.BitLong(intXrefIds.Count);

                foreach (string id in intXrefIds)
                {
                    T(id.Trim());
                }
            }

            bool hasLast = r.Int(75) != 0 && index < refs.Count;
            _data.Bit(hasLast);

            if (hasLast)
            {
                WriteOsnapPointRef(refs, ref index);
            }
        }

        private List<ulong> WrittenHandles(DwgGroups groups, int code) =>
            Written(new List<string>(groups.Each(code)).ConvertAll(DwgRecord.Hex));
    }
}
