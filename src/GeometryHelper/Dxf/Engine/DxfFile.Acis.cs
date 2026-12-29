using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GeometryHelper.Dwg;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        // Where the record of each entity's SAB stands, made once and kept up as records are put in and taken out, so that
        // the SAB of one of 800 regions is found without reading the other 799; null until it is asked for.
        private Dictionary<ulong, AcisPlace> _acisPlaces;

        // The SABs read already, so that a body cloned or drawn again is not decoded again. The file holds their bytes too, as
        // hex, so no more than this much is held beside it, however many bodies the drawing has: some 5 000 of 3 KB each.
        private const int AcisBytesKept = 16 * 1024 * 1024;
        private ConcurrentDictionary<ulong, byte[]> _acisBytes;
        private int _acisBytesHeld;

        // The records taken out with the entities removed, by their handles, each with where it stood.
        private Dictionary<ulong, KeyValuePair<AcisPlace, Rec>> _takenAcis;

        // The number of the schema of the data of ACIS, once the section has been seen to hold it; -1 before.
        private int _acisSchema = -1;
        private List<Piece> _acdsHome;
        private Piece _acdsEnd;

        /// <summary>Where a record of the data store stands: a record of the file as read (no piece), or one of a piece written.</summary>
        private readonly struct AcisPlace
        {
            internal AcisPlace(int slot, Piece piece, int at)
            {
                Slot = slot;
                Piece = piece;
                At = at;
            }

            internal int Slot { get; }

            internal Piece Piece { get; }

            internal int At { get; }
        }

        #region The data store of ACIS data (the section ACDSDATA, from R2013)

        /// <summary>
        /// The SAB of the entity of a handle, as the section ACDSDATA holds it: the bytes of the ACDSRECORD that names the
        /// handle (group 320), its lines of hex (310) joined; null where the file has no record for it. That of an entity
        /// removed is still read, though the file is saved without it.
        /// </summary>
        internal byte[] AcisData(string handle)
        {
            if (handle == null || !TryHex(handle.Trim(), out ulong key) || key == 0)
            {
                return null;
            }

            ConcurrentDictionary<ulong, byte[]> bytes = Volatile.Read(ref _acisBytes);

            if (bytes != null && bytes.TryGetValue(key, out byte[] read))
            {
                return read;
            }

            Dictionary<ulong, AcisPlace> places = Volatile.Read(ref _acisPlaces);

            if (places == null)
            {
                places = IndexAcis();
                Volatile.Write(ref _acisPlaces, places);
            }

            if (places.TryGetValue(key, out AcisPlace place) && Stands(ref places, key, ref place))
            {
                read = SabOf(RecordAt(place));

                if (read != null && Volatile.Read(ref _acisBytesHeld) <= AcisBytesKept - read.Length)
                {
                    bytes = _acisBytes;

                    if (bytes == null)
                    {
                        Interlocked.CompareExchange(ref _acisBytes, new ConcurrentDictionary<ulong, byte[]>(), null);
                        bytes = _acisBytes;
                    }

                    if (bytes.TryAdd(key, read))
                    {
                        Interlocked.Add(ref _acisBytesHeld, read.Length);
                    }
                }

                return read;
            }

            return _takenAcis != null && _takenAcis.TryGetValue(key, out KeyValuePair<AcisPlace, Rec> taken)
                ? SabOf(taken.Value)
                : null;
        }

        // Lets go of the bytes read of a handle's record, which is written over, taken out or put back.
        private void Unread(ulong key)
        {
            if (_acisBytes != null && _acisBytes.TryRemove(key, out byte[] read))
            {
                Interlocked.Add(ref _acisBytesHeld, -read.Length);
            }
        }

        private Rec RecordAt(AcisPlace place) =>
            place.Piece != null ? place.Piece.Records[place.At] : Original(place.Slot);

        // True where the record of a handle still stands where the index has it, or has been found where it stands now: a
        // record written over, or one with others put in before it, is no longer the file's own in its place, and writing over
        // that place would lose them.
        private bool Stands(ref Dictionary<ulong, AcisPlace> places, ulong key, ref AcisPlace place)
        {
            // A record with its bytes still to be made stands where it did, and is not made to be looked at.
            if (
                place.Piece == null ? _slots?[place.Slot] == null
                : place.Piece.Pending is PendingSab waiting && waiting.At == place.At ? true
                : place.At < place.Piece.Records.Count && AcisHandleOf(place.Piece.Records[place.At]) == key
            )
            {
                return true;
            }

            places = IndexAcis();
            Volatile.Write(ref _acisPlaces, places);
            Unread(key);
            return places.TryGetValue(key, out place);
        }

        // The first record of each handle, in the order of the file.
        private Dictionary<ulong, AcisPlace> IndexAcis()
        {
            EndBulkPlace();
            var places = new Dictionary<ulong, AcisPlace>();

            void Take(Rec record, AcisPlace place)
            {
                ulong handle = AcisHandleOf(record);

                if (handle != 0 && !places.ContainsKey(handle))
                {
                    places.Add(handle, place);
                }
            }

            void Pieces(List<Piece> pieces)
            {
                foreach (Piece piece in pieces)
                {
                    for (int i = 0; i < piece.Records.Count; i++)
                    {
                        Take(piece.Records[i], new AcisPlace(-1, piece, i));
                    }
                }
            }

            foreach (Section section in _sections)
            {
                if (section.Name != "ACDSDATA")
                {
                    continue;
                }

                for (int i = section.First; i <= section.Last; i++)
                {
                    List<Piece> slot = _slots?[i];

                    if (slot == null)
                    {
                        Take(Original(i), new AcisPlace(i, null, 0));
                    }
                    else
                    {
                        Pieces(slot);
                    }
                }
            }

            if (_acdsHome != null)
            {
                Pieces(_acdsHome);
            }

            return places;
        }

        // The SAB a record holds: its size (94) and its lines of hex (310) under ASM_Data; null where they are not whole.
        // Read from the bytes of the record as they stand, with no text made of them.
        private static byte[] SabOf(Rec record)
        {
            int size = -1;
            bool data = false;
            var walk = new GroupWalk(record);

            while (size < 0 && walk.Next(out int code, out int start, out int end))
            {
                if (code == 2)
                {
                    data = Is(record.Bytes, start, end, "ASM_Data");
                }
                else if (code == 94 && data)
                {
                    Trim(record.Bytes, ref start, ref end);

                    for (int i = start, value = 0; i < end; i++)
                    {
                        int digit = record.Bytes[i] - '0';

                        if (digit < 0 || digit > 9 || value > (int.MaxValue - digit) / 10)
                        {
                            return null;
                        }

                        size = value = value * 10 + digit;
                    }
                }
            }

            // Each byte is two characters of the record at least.
            if (size <= 0 || size > (record.End - record.Start) / 2)
            {
                return null;
            }

            var bytes = new byte[size];
            int at = 0;
            int high = -1;
            data = false;
            walk = new GroupWalk(record);

            while (at < size && walk.Next(out int code, out int start, out int end))
            {
                if (code == 2)
                {
                    data = Is(record.Bytes, start, end, "ASM_Data");
                }
                else if (code == 310 && data)
                {
                    Trim(record.Bytes, ref start, ref end);

                    for (int i = start; i < end && at < size; i++)
                    {
                        int nibble = Nibble(record.Bytes[i]);

                        if (high < 0)
                        {
                            high = nibble;
                        }
                        else
                        {
                            bytes[at++] = (byte)((high << 4) | nibble);
                            high = -1;
                        }
                    }
                }
            }

            return at == size ? bytes : null;
        }

        private static int Nibble(byte c) =>
            c >= '0' && c <= '9' ? c - '0'
            : c >= 'A' && c <= 'F' ? c - 'A' + 10
            : c >= 'a' && c <= 'f' ? c - 'a' + 10
            : 0;

        // Leaves the blanks at both ends of a value out.
        private static void Trim(byte[] bytes, ref int start, ref int end)
        {
            while (start < end && bytes[start] <= ' ')
            {
                start++;
            }

            while (end > start && bytes[end - 1] <= ' ')
            {
                end--;
            }
        }

        // Whether a value of a record is a word of ASCII, the blanks at its ends aside.
        private static bool Is(byte[] bytes, int start, int end, string word)
        {
            Trim(bytes, ref start, ref end);

            if (end - start != word.Length)
            {
                return false;
            }

            for (int i = 0; i < word.Length; i++)
            {
                if (bytes[start + i] != word[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Takes the record of an entity's SAB out of the data store, as the entity is removed or becomes another: AutoCAD 2021
        /// refuses a drawing whose data names an erased surface. It is kept, to be read and put back by
        /// <see cref="PutBackAcisData"/>. Nothing where the file has none for the handle.
        /// </summary>
        /// <param name="handle">The handle of the entity.</param>
        internal void TakeAcisData(ulong handle)
        {
            Dictionary<ulong, AcisPlace> places = _acisPlaces ?? (_acisPlaces = IndexAcis());

            if (!places.TryGetValue(handle, out AcisPlace place) || !Stands(ref places, handle, ref place))
            {
                return;
            }

            Rec record = RecordAt(place);

            if (place.Piece == null)
            {
                Put(place.Slot, new List<Piece>());
            }
            else
            {
                place.Piece.Records.RemoveAt(place.At);
                _editCount++;
            }

            places.Remove(handle);
            Unread(handle);
            (_takenAcis ?? (_takenAcis = new Dictionary<ulong, KeyValuePair<AcisPlace, Rec>>()))[handle] =
                new KeyValuePair<AcisPlace, Rec>(place, record);
        }

        /// <summary>
        /// Takes out the record of the SAB of the entity of a handle for good, as another object takes its handle: no unerase
        /// is to bring it back.
        /// </summary>
        /// <param name="handle">The handle of the entity.</param>
        internal void ForgetAcisData(string handle)
        {
            if (handle != null && TryHex(handle.Trim(), out ulong key) && key != 0)
            {
                TakeAcisData(key);
                _takenAcis?.Remove(key);
            }
        }

        /// <summary>Puts the record of an entity that is back where it stood; nothing where none was taken for the handle.</summary>
        /// <param name="handle">The handle of the entity.</param>
        internal void PutBackAcisData(ulong handle)
        {
            if (_takenAcis == null || !_takenAcis.TryGetValue(handle, out KeyValuePair<AcisPlace, Rec> taken))
            {
                return;
            }

            _takenAcis.Remove(handle);
            Unread(handle);
            AcisPlace place = taken.Key;
            AcisPlace back;

            if (place.Piece == null)
            {
                // After what has been put in before it since.
                var piece = new Piece(new List<Rec> { taken.Value });
                Put(place.Slot, new List<Piece>(_slots[place.Slot]) { piece });
                back = new AcisPlace(-1, piece, 0);
            }
            else
            {
                int at = Math.Min(place.At, place.Piece.Records.Count);
                place.Piece.Records.Insert(at, taken.Value);
                _editCount++;
                back = new AcisPlace(-1, place.Piece, at);
            }

            // Noted where it stands now: reading the store anew for each of many put back reads it as often.
            if (_acisPlaces != null)
            {
                _acisPlaces[handle] = back;
            }
        }

        // The number and name of each schema the section ACDSDATA holds.
        private List<KeyValuePair<int, string>> AcisSchemasHeld()
        {
            var held = new List<KeyValuePair<int, string>>();

            foreach (Rec record in AcisRecords())
            {
                if (record.Type != "ACDSSCHEMA")
                {
                    continue;
                }

                int number = -1;
                string name = null;
                EachGroup(record, (code, start, end) =>
                {
                    if (code == 90 && number < 0)
                    {
                        int.TryParse(
                            Text(record, start, end).Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out number
                        );
                    }
                    else if (code == 1 && name == null)
                    {
                        name = Text(record, start, end).Trim();
                    }
                });

                if (number >= 0 && name != null)
                {
                    held.Add(new KeyValuePair<int, string>(number, name));
                }
            }

            return held;
        }

        // The schemas given, as lines of DwgTranscoder.AcisSchemas, as records of the file.
        private List<Rec> SchemaRecords(List<string> schemas)
        {
            var records = new List<Rec>();

            foreach (string schema in schemas)
            {
                string[] parts = schema.Split('|');
                var b = new Builder(this);

                for (int i = 0; i + 1 < parts.Length; i += 2)
                {
                    b.Group(int.Parse(parts[i], CultureInfo.InvariantCulture), parts[i + 1]);
                }

                records.Add(b.Done(parts[1]));
            }

            return records;
        }

        // The records of the section ACDSDATA as they are now, those of one made for the first record put in among them.
        private List<Rec> AcisRecords()
        {
            var records = new List<Rec>();

            foreach (Section section in _sections)
            {
                if (section.Name == "ACDSDATA")
                {
                    records.AddRange(Current(section.First, section.Last + 1));
                }
            }

            // A section made for the first record put in a file, which the file as read does not list.
            if (_acdsHome != null)
            {
                foreach (Piece piece in _acdsHome)
                {
                    records.AddRange(piece.Records);
                }
            }

            return records;
        }

        /// <summary>
        /// Puts the SAB of an entity into the section ACDSDATA, as AutoCAD writes it: a record of the handle (320) and the bytes
        /// in lines of 127 (94 and 310), before the section's end. A file with no section is given one, before its EOF, with the
        /// schemas AutoCAD writes for ACIS data.
        /// </summary>
        /// <param name="handle">The handle of the entity.</param>
        /// <param name="sab">The SAB.</param>
        internal void AddAcisData(string handle, byte[] sab)
        {
            // A section there may hold only the schema of the sheet previews: the schemas of ACIS data go with the record.
            // Once the schema is known to be there, the records are not read for it again: 800 copies read them 800 times.
            int number = _acisSchema;
            List<Rec> added =
                number >= 0
                    ? new List<Rec>()
                    : SchemaRecords(DwgTranscoder.AcisSchemasFor(AcisSchemasHeld(), out number));
            _acisSchema = number;
            var piece = new Piece(new List<Rec> { AcisRecord(handle, sab, number) });

            // The handle's entry, where the index is made: the record stands after the schemas put in the piece.
            bool named = TryHex(handle.Trim(), out ulong key) && key != 0;

            if (named)
            {
                Unread(key);
            }

            void Indexed(int at)
            {
                if (_acisPlaces != null && named)
                {
                    _acisPlaces[key] = new AcisPlace(-1, piece, at);
                    _takenAcis?.Remove(key);
                }
            }

            if (_acdsHome != null)
            {
                // A section made here holds the schemas from its first record of data on.
                piece.Records.InsertRange(0, added);
                Indexed(added.Count);
                _acdsHome.Insert(_acdsHome.IndexOf(_acdsEnd), piece);
                _editCount++;
                return;
            }

            foreach (Section section in _sections)
            {
                if (section.Name == "ACDSDATA")
                {
                    // The schemas stand before the first record of data: AutoCAD 2021 refuses a schema after it ("Too
                    // much information found in ACDSDATA section").
                    if (added.Count > 0)
                    {
                        int data = section.First;

                        while (data < section.Last && Original(data).Type != "ACDSRECORD")
                        {
                            data++;
                        }

                        PutBefore(data, new Piece(added));
                    }

                    PutBefore(section.Last, piece);
                    Indexed(0);
                    return;
                }
            }

            // No section: SECTION, the schemas, the record and ENDSEC go before the EOF, the last record of the file.
            var records = new List<Rec>();
            var open = new Builder(this);
            open.Group(0, "SECTION");
            open.Group(2, "ACDSDATA");
            open.Group(70, "2");
            open.Group(71, "8");
            records.Add(open.Done("SECTION"));

            piece.Records.InsertRange(0, added);
            Indexed(added.Count);
            var head = new Piece(records);
            var close = new Builder(this);
            close.Group(0, "ENDSEC");
            _acdsEnd = new Piece(new List<Rec> { close.Done("ENDSEC") });
            int eof = _starts.Length - 1;
            _acdsHome = PutBefore(eof, head);
            _acdsHome.Insert(_acdsHome.Count - 1, piece);
            _acdsHome.Insert(_acdsHome.Count - 1, _acdsEnd);
            _editCount++;
        }

        /// <summary>
        /// Gives the entity of a handle other bytes for its SAB, in the record the section ACDSDATA holds for it, as a region
        /// moved is given the body it has become.
        /// </summary>
        /// <param name="handle">The handle of the entity.</param>
        /// <param name="sab">The SAB.</param>
        /// <returns>False where the file has no record for the handle.</returns>
        internal bool SetAcisData(string handle, byte[] sab)
        {
            if (handle == null || !TryHex(handle.Trim(), out ulong key) || key == 0)
            {
                return false;
            }

            Dictionary<ulong, AcisPlace> places = _acisPlaces ?? (_acisPlaces = IndexAcis());

            if (!places.TryGetValue(key, out AcisPlace place) || !Stands(ref places, key, ref place))
            {
                return false;
            }

            int number = _acisSchema;

            if (number < 0)
            {
                // The record is there, so the section holds its schema: the number is the file's from here on.
                DwgTranscoder.AcisSchemasFor(AcisSchemasHeld(), out number);
                _acisSchema = number;
            }

            Unread(key);

            Rec replacement = AcisRecord(handle, sab, number);

            if (place.Piece == null)
            {
                var piece = new Piece(new List<Rec> { replacement });
                Put(place.Slot, new List<Piece> { piece });
                places[key] = new AcisPlace(-1, piece, 0);
            }
            else
            {
                place.Piece.Records[place.At] = replacement;
                _editCount++;
            }

            return true;
        }

        /// <summary>The handle an ASM_Data ACDSRECORD names (group 320); 0 for any other record or one that names none.</summary>
        private ulong AcisHandleOf(Rec record)
        {
            ulong handle = 0;
            bool hasAsm = false;
            bool naming = true;

            if (record.Type != "ACDSRECORD")
            {
                return handle;
            }

            // The handle stands before the bytes: once both are seen, the lines of hex are not walked.
            var walk = new GroupWalk(record);

            while (!(hasAsm && handle != 0) && walk.Next(out int code, out int start, out int end))
            {
                if (code == 2)
                {
                    naming = Is(record.Bytes, start, end, "AcDbDs::ID");
                    hasAsm |= Is(record.Bytes, start, end, "ASM_Data");
                }
                else if (code == 320 && naming)
                {
                    TryHex(Text(record, start, end).Trim(), out handle);
                }
            }

            return hasAsm ? handle : 0;
        }

        /// <summary>The record of an entity's SAB, as AutoCAD writes it: the handle (320) and the bytes in lines of 127 (94 and 310).</summary>
        private Rec AcisRecord(string handle, byte[] sab, int schema)
        {
            var record = new Builder(this);
            record.Group(0, "ACDSRECORD");
            record.Group(90, schema.ToString(CultureInfo.InvariantCulture));
            record.Group(2, "AcDbDs::ID");
            record.Group(280, "10");
            record.Group(320, handle);
            record.Group(2, "ASM_Data");
            record.Group(280, "15");
            record.Group(94, sab.Length.ToString(CultureInfo.InvariantCulture));
            // The digits by hand: a string made for each byte took three quarters of the time of a body moved.
            const string Digits = "0123456789ABCDEF";
            var hex = new char[254];

            for (int at = 0; at < sab.Length; at += 127)
            {
                int length = 0;

                for (int i = at; i < Math.Min(at + 127, sab.Length); i++)
                {
                    hex[length++] = Digits[sab[i] >> 4];
                    hex[length++] = Digits[sab[i] & 15];
                }

                record.Group(310, new string(hex, 0, length));
            }

            return record.Done("ACDSRECORD");
        }

        #endregion
    }
}
