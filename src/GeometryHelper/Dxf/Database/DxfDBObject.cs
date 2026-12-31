using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// An object of a DXF file, as AutoCAD's <c>DBObject</c> is one of a drawing: an entity, a table, a record of a table.
    /// It has its handle, its owner's handle, its extended data and the handle of its extension dictionary, read from its
    /// record as the file writes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Objects are used directly, as AutoCAD's are inside a transaction, with no <c>ObjectId</c> and no transaction: an object
    /// read from a <see cref="DxfDatabase"/> is the same object each time it is reached, and a change to it is written into
    /// its record at once, every other record of the file keeping its bytes.
    /// </para>
    /// <para>
    /// An object made in code, such as <c>new DxfLine(start, end)</c>, is in no file until it is added to one: it has no
    /// handle and no owner then, and is given both when it is added.
    /// </para>
    /// </remarks>
    public abstract partial class DxfDBObject
    {
        private DxfItem _item;

        // The extended data set on an object that is in no file yet, which it is given when it is bound to a record: held here,
        // and not in a field, for the few objects that have any (a table record made in code), where a field cost 8 bytes
        // in each of the million entities a drawing of that size makes objects of.
        private static readonly ConditionalWeakTable<DxfDBObject, List<DxfTypedValue>> PendingXData =
            new ConditionalWeakTable<DxfDBObject, List<DxfTypedValue>>();

        /// <summary>An object made in code, given its record when it is added to a file.</summary>
        private protected DxfDBObject() { }

        /// <summary>An object of a record, the one that stands for it from now on.</summary>
        private protected DxfDBObject(DxfItem item)
            : this(item, true) { }

        /// <summary>
        /// An object of a record, which stands for it from now on where <paramref name="bind"/> is true, and where it is
        /// false is only read from it: the record does not hold it, so that the next object asked for it is another, as one
        /// made for a read that keeps nothing of it, such as the display of a million LINEs.
        /// </summary>
        private protected DxfDBObject(DxfItem item, bool bind)
        {
            // An object made for a record has no extended data set before it, so none is looked for, as Bind looks.
            _item = item;

            if (bind)
            {
                item.KeepWrapper(this);
            }
        }

        /// <summary>The record the object stands for: in its file, or in the file of its own an entity made in code is held in; null for a table record made in code.</summary>
        internal DxfItem Item => _item;

        /// <summary>Whether the object is of a file that has no record of it, as model space of a file of R12 with no block $MODEL_SPACE: its extended data has nowhere to go.</summary>
        internal virtual bool HasNoRecord => false;

        /// <summary>Whether the object is in a file to be saved, not one made in code and not yet added.</summary>
        internal bool IsResident => _item != null && !_item.File.IsDetached;

        /// <summary>
        /// Aims an object no record holds at another record, as <see cref="DxfEntity.Glance"/> reads one record after another
        /// with the same object: from then on it reads that record. Not for an object a record holds or anything else holds.
        /// </summary>
        internal void Aim(DxfItem item)
        {
            _item = item;
        }

        /// <summary>Makes the object stand for a record: one it was read from, or the one written when it was added to a file.</summary>
        internal void Bind(DxfItem item)
        {
            _item = item;
            item.KeepWrapper(this);

            if (PendingXData.TryGetValue(this, out List<DxfTypedValue> data))
            {
                PendingXData.Remove(this);
                WriteXData(data, false);
            }
        }

        /// <summary>
        /// Gets the handle of the object (group 5, 105 for a DIMSTYLE) as the file writes it in hexadecimal, the spaces around
        /// it taken off, such as <c>2F</c>; null for an object in no file, and in a file that writes none, as many of R12 do.
        /// </summary>
        public string Handle => IsResident ? _item.Handle : null;

        /// <summary>
        /// Gets the handle of the object's owner (its first group 330, outside the groups of the applications): the
        /// BLOCK_RECORD of model space for an entity of model space, the table for a record of a table. Null for an object in
        /// no file, and in a file of R12, which writes no owners.
        /// </summary>
        public string OwnerHandle => IsResident ? _item.File.OwnerOf(_item) : null;

        /// <summary>
        /// Gets whether the object has been erased from its file: it is read still, as it was, but is no longer saved. An erased
        /// object of the OBJECTS section and an erased record of a table are not changed; an erased entity is written, as
        /// AutoCAD 2021 writes one opened erased, and <see cref="DxfDatabase.UneraseObjects(IEnumerable{DxfEntity})"/> brings it
        /// back as written: a LINE 10 long erased, given colour 3 and brought back is that LINE in green. An erased POLYLINE
        /// takes vertices and a type. Refused are: an attribute put into an erased INSERT, a vertex or an attribute erased on its
        /// own, a vertex or a face of an erased mesh, and the cells of an erased table.
        /// </summary>
        public bool IsErased => _item != null && _item.IsRemoved;

        /// <summary>
        /// Gets the handles of the object's reactors (the groups 330 of its <c>{ACAD_REACTORS</c>), in the order of its record, as
        /// AutoCAD's <c>GetPersistentReactorIds</c> gives their ids: the DIMASSOC of each associative dimension tied to a line, the
        /// GROUPs it is in. Empty for an object in no file or with none; a new list on each call, read as it was for one erased.
        /// </summary>
        /// <returns>The handles.</returns>
        public IReadOnlyList<string> GetPersistentReactorIds() =>
            _item == null || !IsResident || HasNoRecord
                ? (IReadOnlyList<string>)Array.Empty<string>()
                : _item.File.ReactorsOf(_item).AsReadOnly();

        /// <summary>
        /// Gets the object's extension dictionary, as AutoCAD's <c>ExtensionDictionary</c> gives its id: the DICTIONARY of the
        /// OBJECTS section its group <c>{ACAD_XDICTIONARY</c> names (360), which holds what applications keep with it; null
        /// where it has none, or names one the file has not.
        /// </summary>
        public DxfDBDictionary ExtensionDictionary
        {
            get
            {
                _item?.File.StandByExtension(_item);
                string handle = _item == null ? null : _item.File.ExtensionDictionaryOf(_item);
                DxfItem dictionary = handle == null ? null : _item.File.ObjectItem(handle);
                return dictionary == null ? null : OfObject(dictionary) as DxfDBDictionary;
            }
        }

        /// <summary>
        /// Gives the object an extension dictionary, as AutoCAD's <c>CreateExtensionDictionary</c>: an empty DICTIONARY at the end
        /// of the OBJECTS section, owned hard by the object (280 of 1) and naming it as its owner (330) but not as its reactor,
        /// its handle written into the object's record as the group <c>{ACAD_XDICTIONARY</c> straight after its handle, before
        /// its reactors, as AutoCAD 2021 writes it for a LINE, a layer, a block, a table of the drawing and an object of the
        /// OBJECTS section alike. Nothing where it has one.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the object is in no file; is an erased record or object, or a vertex or an attribute that was
        /// erased on its own; or its file is one of R12, which has no OBJECTS section, or writes no
        /// handles.</exception>
        public void CreateExtensionDictionary()
        {
            if (ExtensionDictionary != null)
            {
                return;
            }

            // AutoCAD 2021 gives an erased entity its dictionary too; an erased object or record has none made.
            DxfFile file = InFile("be given an extension dictionary", _item != null && DxfFile.IsErasedEntity(_item));
            OfObject(DxfTable.MakeExtensionDictionary(file, _item, true));
        }

        /// <summary>
        /// Takes out the object's extension dictionary where it is empty, as AutoCAD's <c>ReleaseExtensionDictionary</c>: the
        /// DICTIONARY erased and the group <c>{ACAD_XDICTIONARY</c> taken out of the object's record. Nothing where it has none.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the dictionary has entries, as AutoCAD answers
        /// eContainerNotEmpty, or the object is erased.</exception>
        public void ReleaseExtensionDictionary()
        {
            DxfDBDictionary dictionary = ExtensionDictionary;

            if (dictionary == null)
            {
                return;
            }

            if (dictionary.Count > 0)
            {
                throw new InvalidOperationException(
                    "The extension dictionary of the object has "
                        + dictionary.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " entries, and is released only when empty, as AutoCAD answers eContainerNotEmpty."
                );
            }

            DxfFile file = InFile("release its extension dictionary");
            file.SetExtensionDictionary(_item, null);
            file.RemoveRecord(dictionary.Item);
        }

        /// <summary>
        /// Gives the object's extension dictionary, with what it holds, to another object of its file, as ATTSYNC keeps an
        /// attribute's when it makes the attribute anew: the dictionary keeps its handle, is owned by the other object and names
        /// it as its reactor where it named this one so, and this one has none from then on. Nothing where this one has none or
        /// the other has one.
        /// </summary>
        internal void MoveExtensionDictionaryTo(DxfDBObject other)
        {
            string handle = IsResident ? _item.File.ExtensionDictionaryOf(_item) : null;

            if (handle == null || !other.IsResident || other.ExtensionDictionary != null)
            {
                return;
            }

            DxfFile file = _item.File;
            DxfItem dictionary = file.ObjectItem(handle);
            file.SetExtensionDictionary(_item, null);
            file.SetExtensionDictionary(other._item, handle);

            if (dictionary != null)
            {
                DxfField.Reown(file, dictionary, Handle, other.Handle);
            }
        }

        /// <summary>
        /// Gives a copy of an object, added to the object's own drawing, the data its original keeps in its extension
        /// dictionary, as AutoCAD 2021's COPY and MIRROR copy it (probed in its console, mirror-4 GHM4B, GHM4E): a dictionary
        /// of its own, owned by the copy, holding every XRECORD of the original's and every DICTIONARY of XRECORDs and
        /// dictionaries, each a new object in its place with the same name, groups and order, owned by the dictionary above it.
        /// What a copied XRECORD points at (330, 340, 350 and 360 among its data) among the objects copied, the original
        /// included, it points at the copy of: a pointer at the original entity names the copy, one at the original's XRECORD
        /// its copy. An ownership pointer (350, 360) at an XRECORD, or a dictionary of them, outside the objects copied names a
        /// clone of that object, owned by the copied XRECORD (mirror-5 GHM5GPTR); a pointer at any other object stays. The
        /// entries stand in the copy's dictionary ordered by name, as AutoCAD keeps them. An original with an empty dictionary
        /// gives its copy an empty one; one whose dictionary holds only entries of another kind (contexts, a clip, a
        /// representation, fields), which other code copies, gives none here. Entries the copy has already are left as they are.
        /// </summary>
        /// <param name="source">The object copied, in the same drawing.</param>
        internal void KeepExtensionOf(DxfDBObject source)
        {
            DxfDBDictionary from =
                !IsResident || !source.IsResident || source.Item.File != Item.File ? null : source.ExtensionDictionary;

            if (from == null)
            {
                return;
            }

            var entries = new List<DxfDBDictionaryEntry>();

            foreach (DxfDBDictionaryEntry entry in from)
            {
                if (IsPlainData(entry.Value))
                {
                    entries.Add(entry);
                }
            }

            if (from.Count > 0 && entries.Count == 0)
            {
                return;
            }

            CreateExtensionDictionary();
            DxfDBDictionary extension = ExtensionDictionary;
            var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [source.Handle] = Handle,
                [from.Handle] = extension.Handle,
            };
            var made = new List<DxfItem>();

            foreach (DxfDBDictionaryEntry entry in entries)
            {
                if (!extension.Contains(entry.Key))
                {
                    CopyData(extension, entry.Key, entry.Value, mapped, made);
                }
            }

            // Every copy has its handle now: the pointers of the XRECORDs go to the copies of what they pointed at, and an object an
            // ownership pointer (350, 360) names outside the copied set is cloned with them, which adds to the list as it goes.
            DxfFile file = Item.File;

            for (int m = 0; m < made.Count; m++)
            {
                DxfItem item = made[m];

                if (item.Type != "XRECORD")
                {
                    continue;
                }

                IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(item);
                bool data = false;

                for (int i = 0; i < groups.Count; i++)
                {
                    int code = groups[i].TypeCode;

                    if (code == 100)
                    {
                        data = groups[i].Value.Trim() == "AcDbXrecord";
                    }
                    else if (data && (code == 330 || code == 340 || code == 350 || code == 360))
                    {
                        string pointed = groups[i].Value.Trim();

                        if (
                            mapped.TryGetValue(pointed, out string copy)
                            || (
                                (code == 350 || code == 360)
                                && CloneOutside(file, pointed, item, mapped, made, out copy)
                            )
                        )
                        {
                            file.SetValueAt(item, i, copy);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Clones the XRECORD, or the dictionary of them, that an ownership pointer (350 or 360) of a copied XRECORD names
        /// outside the objects copied, as AutoCAD 2021's COPY clones it (probed, GHM5GPTR): a new object owned by the copied
        /// XRECORD, in no dictionary, keeping the reactor its original had, the entries of a dictionary cloned below it; a pointer
        /// at the same object again names the same clone. False, with nothing cloned, for any other object (an entity, a
        /// dictionary of other kinds), which the pointer keeps naming.
        /// </summary>
        private static bool CloneOutside(
            DxfFile file,
            string handle,
            DxfItem owner,
            Dictionary<string, string> mapped,
            List<DxfItem> made,
            out string clone
        )
        {
            clone = null;
            DxfItem target = file.ObjectItem(handle);
            DxfDBObject value = target == null ? null : OfObject(target);

            if (!IsPlainData(value))
            {
                return false;
            }

            IReadOnlyList<DxfTypedValue> groups = file.GroupsOf(target);
            var dictionary = value as DxfDBDictionary;
            int start = 0;
            string reactor = null;

            while (start < groups.Count && groups[start].TypeCode != 100)
            {
                if (groups[start].TypeCode == 330 && start > 0 && groups[start - 1].TypeCode == 102 && reactor == null)
                {
                    reactor = groups[start].Value;
                }

                start++;
            }

            DxfItem copy = file.AddObject(target.Type, owner.Handle, b =>
            {
                for (int i = start; i < groups.Count && !(dictionary != null && groups[i].TypeCode == 3); i++)
                {
                    b.Group(groups[i].TypeCode, groups[i].Value);
                }
            });

            // AddObject names the owner as its reactor: the clone keeps the reactor of the object it is cloned from.
            if (reactor != null)
            {
                IReadOnlyList<DxfTypedValue> cloned = file.GroupsOf(copy);

                for (int i = 1; i < cloned.Count; i++)
                {
                    if (cloned[i].TypeCode == 330 && cloned[i - 1].TypeCode == 102)
                    {
                        file.SetValueAt(copy, i, reactor);
                        break;
                    }
                }
            }

            mapped[handle] = copy.Handle;
            made.Add(copy);
            clone = copy.Handle;

            if (dictionary != null)
            {
                var below = (DxfDBDictionary)OfObject(copy);
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { handle };

                foreach (DxfDBDictionaryEntry entry in dictionary)
                {
                    CopyData(below, entry.Key, entry.Value, mapped, made, visited);
                }
            }

            return true;
        }

        /// <summary>Whether an entry of an extension dictionary is user data: an XRECORD, or a dictionary every entry of which is.</summary>
        private static bool IsPlainData(DxfDBObject value) =>
            IsPlainData(value, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        private static bool IsPlainData(DxfDBObject value, HashSet<string> visited)
        {
            if (value == null)
            {
                return false;
            }

            if (value.Handle != null && !visited.Add(value.Handle))
            {
                return false;
            }

            if (value.Item.Type == "XRECORD")
            {
                return true;
            }

            if (!(value is DxfDBDictionary dictionary) || value.Item.Type != "DICTIONARY")
            {
                return false;
            }

            foreach (DxfDBDictionaryEntry entry in dictionary)
            {
                if (!IsPlainData(entry.Value, visited))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Copies an XRECORD or a dictionary of them into a dictionary under a name, the entries of a dictionary in their order; each copy is noted by handle in <paramref name="mapped"/> and in <paramref name="made"/>.</summary>
        private static void CopyData(
            DxfDBDictionary owner,
            string name,
            DxfDBObject value,
            Dictionary<string, string> mapped,
            List<DxfItem> made,
            HashSet<string> visited = null
        )
        {
            visited = visited ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (value == null || (value.Handle != null && !visited.Add(value.Handle)))
            {
                return;
            }

            IReadOnlyList<DxfTypedValue> groups = value.Item.File.GroupsOf(value.Item);
            var dictionary = value as DxfDBDictionary;
            int start = 0;

            while (start < groups.Count && groups[start].TypeCode != 100)
            {
                start++;
            }

            DxfItem copy = owner.AddSorted(name, value.Item.Type, b =>
            {
                // A dictionary's entries are added after it, each copied.
                for (int i = start; i < groups.Count && !(dictionary != null && groups[i].TypeCode == 3); i++)
                {
                    b.Group(groups[i].TypeCode, groups[i].Value);
                }
            });

            mapped[value.Handle] = copy.Handle;
            made.Add(copy);

            if (dictionary != null)
            {
                var below = (DxfDBDictionary)OfObject(copy);

                foreach (DxfDBDictionaryEntry entry in dictionary)
                {
                    CopyData(below, entry.Key, entry.Value, mapped, made, visited);
                }
            }
        }

        /// <summary>
        /// Gets the bytes the object keeps under a key, as AutoCAD's <c>GetBinaryDataForKey</c>: those of the XRECORD of that name
        /// in its extension dictionary, its groups 310 one after another.
        /// </summary>
        /// <param name="key">The name, letters of either case the same.</param>
        /// <returns>The bytes; null where the object has no extension dictionary, no entry of the name, or one that is not an XRECORD.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the key is null.</exception>
        public byte[] GetBinaryDataForKey(string key)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            DxfDBDictionary dictionary = ExtensionDictionary;

            if (
                dictionary == null
                || !dictionary.Contains(key)
                || !(dictionary.GetAt(key) is DxfDBObject data)
                || data.Item.Type != "XRECORD"
            )
            {
                return null;
            }

            var bytes = new List<byte>();

            foreach (DxfTypedValue group in data.Item.File.ObjectGroupsOf(data.Item))
            {
                if (group.TypeCode == 310)
                {
                    bytes.AddRange(DxfBinary.Bytes(group.Value));
                }
            }

            return bytes.ToArray();
        }

        /// <summary>
        /// Keeps bytes with the object under a key, as AutoCAD's <c>SetBinaryDataForKey</c>: an XRECORD of that name in its
        /// extension dictionary, made where it has none, its bytes written as groups 310 of 127 bytes each, as AutoCAD writes
        /// binary data; the bytes of an XRECORD of the name replaced. Bytes the same as those kept change nothing.
        /// </summary>
        /// <param name="key">The name.</param>
        /// <param name="chunk">The bytes.</param>
        /// <exception cref="ArgumentNullException">Thrown when the key or the bytes are null.</exception>
        /// <exception cref="ArgumentException">Thrown when the key is empty or has a control character in it, or names an entry
        /// that is not an XRECORD.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in no file, is erased, or its file has no
        /// OBJECTS section.</exception>
        public void SetBinaryDataForKey(string key, byte[] chunk)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            if (chunk == null)
            {
                throw new ArgumentNullException(nameof(chunk));
            }

            DxfDBDictionary.CheckKey(key, nameof(key));
            byte[] now = GetBinaryDataForKey(key);

            if (now != null && DxfBinary.Same(now, chunk))
            {
                return;
            }

            DxfFile file = InFile("keep binary data");
            var groups = new List<KeyValuePair<int, string>>();

            foreach (string line in DxfBinary.Lines(chunk))
            {
                groups.Add(new KeyValuePair<int, string>(310, line));
            }

            CreateExtensionDictionary();
            DxfDBDictionary dictionary = ExtensionDictionary;

            if (dictionary.Contains(key))
            {
                DxfDBObject data = dictionary.GetAt(key);

                if (data == null || data.Item.Type != "XRECORD")
                {
                    throw new ArgumentException(
                        "The entry "
                            + key
                            + " of the extension dictionary is not an XRECORD, which binary data is kept in.",
                        nameof(key)
                    );
                }

                file.ReplaceOwn(data.Item, 0, new HashSet<int> { 310 }, groups, XrecordOrder, false);
                return;
            }

            dictionary.Add(key, "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }
            });
        }

        // The groups of AcDbXrecord in the order AutoCAD writes them: its cloning, then its data.
        private static readonly IReadOnlyList<int> XrecordOrder = Array.AsReadOnly(new[] { 100, 280, 310 });

        /// <summary>
        /// Moves, turns, scales or mirrors the object's extended data by a transformation, as AutoCAD's <c>XDataTransformBy</c>:
        /// a position of the world (1011, 1021, 1031) is moved, a displacement (1012) turned and scaled but not moved, a direction
        /// (1013) turned but kept its length, a distance (1041) and a scale factor (1042) scaled by the transformation's scale, the
        /// greatest stretch of its axes, and made negative by a mirror; a plain point (1010) and every other group kept, as
        /// AutoCAD keeps them. A value the transformation leaves as it was keeps its text, and an object whose data it leaves is
        /// not written. A distance of 10 and a scale factor of 2 mirrored across the X axis come out as -10 and -2, as AutoCAD's
        /// <c>MIRROR</c> gives them, and mirrored and doubled as -20 and -4.
        /// </summary>
        /// <param name="transform">The transformation.</param>
        /// <exception cref="ArgumentNullException">Thrown when the transformation is null.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when an erased record or object is changed, or a vertex or an attribute that was erased on its
        /// own.</exception>
        public void XDataTransformBy(GeoTransform3 transform)
        {
            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            List<DxfTypedValue> data = TransformedData(transform);

            if (data != null)
            {
                WriteXData(data, false);
            }
        }

        /// <summary>The extended data moved by a transformation, as <see cref="XDataTransformBy"/> moves it; null where it leaves it as it is.</summary>
        private protected List<DxfTypedValue> TransformedData(GeoTransform3 transform) =>
            TransformedData(XData, transform);

        /// <summary>Extended data moved by a transformation, as <see cref="XDataTransformBy"/> moves it; null where it leaves it as it is.</summary>
        private protected static List<DxfTypedValue> TransformedData(
            IReadOnlyList<DxfTypedValue> xdata,
            GeoTransform3 transform
        )
        {
            var data = new List<DxfTypedValue>(xdata);
            double scale = 0.0;

            for (int c = 0; c < 3; c++)
            {
                scale = Math.Max(
                    scale,
                    Math.Sqrt(
                        transform[0, c] * transform[0, c]
                            + transform[1, c] * transform[1, c]
                            + transform[2, c] * transform[2, c]
                    )
                );
            }

            // A mirror turns a distance and a scale factor negative, as AutoCAD does: the stretch takes the sign of the
            // determinant, read on the axes as unit lengths so that the sign holds down to a stretch of 1E-120, where the
            // determinant itself underflows.
            if (ReversesHandedness(transform))
            {
                scale = -scale;
            }

            bool changed = false;

            for (int i = 0; i < data.Count; i++)
            {
                int code = data[i].TypeCode;

                if (code == 1041 || code == 1042)
                {
                    if (Numbers.TryRead(data[i].Value, out double value) && Guard.IsFinite(value))
                    {
                        changed |= Moved(data, i, value * scale, value);
                    }

                    continue;
                }

                if (code < 1011 || code > 1013)
                {
                    continue;
                }

                // The last y and z after the x are the point's: R12 writes a world position as x, a y and a z that count
                // for nothing, then its y and z.
                int y = -1;
                int z = -1;
                int last = i;

                while (
                    last + 1 < data.Count
                    && (data[last + 1].TypeCode == code + 10 || data[last + 1].TypeCode == code + 20)
                )
                {
                    last++;

                    if (data[last].TypeCode == code + 10)
                    {
                        y = last;
                    }
                    else
                    {
                        z = last;
                    }
                }
                double[] was = { Read(data, i), Read(data, y), Read(data, z) };
                double[] now;

                if (code == 1011)
                {
                    GeoPoint3 moved = transform.Transform(new GeoPoint3(was[0], was[1], was[2]));
                    now = new[] { moved.X, moved.Y, moved.Z };
                }
                else
                {
                    var vector = new GeoVector3(was[0], was[1], was[2]);
                    GeoVector3 turned = transform.Transform(vector);

                    if (code == 1013)
                    {
                        double vLen = vector.Length;
                        double tLen = turned.Length;

                        // Below ~1.5E-154 the squared norm underflows or goes subnormal, losing direction or collapsing to 0.
                        if (vLen >= 1.5E-154 && tLen >= 1.5E-154 && Guard.IsFinite(vLen) && Guard.IsFinite(tLen))
                        {
                            turned = turned.Multiply(vLen / tLen);
                        }
                        else
                        {
                            double vScale = Math.Max(
                                Math.Abs(vector.X),
                                Math.Max(Math.Abs(vector.Y), Math.Abs(vector.Z))
                            );
                            double tScale = Math.Max(
                                Math.Abs(turned.X),
                                Math.Max(Math.Abs(turned.Y), Math.Abs(turned.Z))
                            );

                            if (vScale > 0.0 && tScale > 0.0 && Guard.IsFinite(vScale) && Guard.IsFinite(tScale))
                            {
                                double vUnitLen = new GeoVector3(
                                    vector.X / vScale,
                                    vector.Y / vScale,
                                    vector.Z / vScale
                                ).Length;
                                double tUnitLen = new GeoVector3(
                                    turned.X / tScale,
                                    turned.Y / tScale,
                                    turned.Z / tScale
                                ).Length;
                                turned = new GeoVector3(
                                    turned.X / tScale,
                                    turned.Y / tScale,
                                    turned.Z / tScale
                                ).Multiply(vScale * (vUnitLen / tUnitLen));
                            }
                            else
                            {
                                turned = vector;
                            }
                        }
                    }

                    now = new[] { turned.X, turned.Y, turned.Z };
                }

                changed |= Moved(data, i, now[0], was[0]);

                if (y >= 0)
                {
                    changed |= Moved(data, y, now[1], was[1]);
                }

                if (z >= 0)
                {
                    changed |= Moved(data, z, now[2], was[2]);
                }

                i = last;
            }

            return changed ? data : null;
        }

        /// <summary>
        /// Whether a transformation reverses handedness, as a mirror does: the triple product of its three axes taken as unit
        /// vectors is negative. A transformation with an axis of no length, which flattens space, does not.
        /// </summary>
        private static bool ReversesHandedness(GeoTransform3 transform)
        {
            var axes = new double[3][];

            for (int c = 0; c < 3; c++)
            {
                double x = transform[0, c];
                double y = transform[1, c];
                double z = transform[2, c];
                double length = Math.Sqrt(x * x + y * y + z * z);

                if (!(length > 0.0) || !Guard.IsFinite(length))
                {
                    return false;
                }

                axes[c] = new[] { x / length, y / length, z / length };
            }

            double triple =
                axes[0][0] * (axes[1][1] * axes[2][2] - axes[1][2] * axes[2][1])
                - axes[0][1] * (axes[1][0] * axes[2][2] - axes[1][2] * axes[2][0])
                + axes[0][2] * (axes[1][0] * axes[2][1] - axes[1][1] * axes[2][0]);
            return triple < 0.0;
        }

        /// <summary>The number of a group of extended data; nought where there is none or it is not a finite number.</summary>
        private static double Read(List<DxfTypedValue> data, int at) =>
            at >= 0 && Numbers.TryRead(data[at].Value, out double value) && Guard.IsFinite(value) ? value : 0.0;

        /// <summary>A group of extended data given a number, where it is finite and differs to the bit from the one it has.</summary>
        private static bool Moved(List<DxfTypedValue> data, int at, double now, double was)
        {
            if (!Guard.IsFinite(now) || BitConverter.DoubleToInt64Bits(now) == BitConverter.DoubleToInt64Bits(was))
            {
                return false;
            }

            data[at] = new DxfTypedValue(data[at].TypeCode, Numbers.Exact(now + 0.0));
            return true;
        }

        /// <summary>The file of the object, which it is in and not erased from, for what is to be done.</summary>
        private protected DxfFile InFile(string what, bool erasedToo = false)
        {
            if (_item == null || !IsResident || HasNoRecord)
            {
                throw new InvalidOperationException(
                    "The " + GetType().Name + " is in no file to " + what + ": add it to one first."
                );
            }

            if (IsErased && !erasedToo)
            {
                throw new InvalidOperationException(
                    "The " + GetType().Name + " " + (Handle ?? string.Empty) + " is erased, and is not changed."
                );
            }

            return _item.File;
        }

        /// <summary>
        /// The object of a record of the OBJECTS section, made once: a <see cref="DxfDBDictionary"/> for a DICTIONARY, a
        /// <see cref="DxfXrecord"/> for an XRECORD, a <see cref="DxfGroup"/> for a GROUP, a <see cref="DxfLayout"/> for a LAYOUT,
        /// a <see cref="DxfPlotSettings"/> for a PLOTSETTINGS, a <see cref="DxfMLeaderStyle"/> for an MLEADERSTYLE, a
        /// <see cref="DxfTableStyle"/> for a TABLESTYLE, a <see cref="DxfField"/> for a FIELD, a <see cref="DxfMlineStyle"/> for an MLINESTYLE, a <see cref="DxfSun"/> for a SUN,
        /// a <see cref="DxfGeoData"/> for a GEODATA, a <see cref="DxfDataLink"/> for a DATALINK, a <see cref="DxfRasterImageDef"/>
        /// for an IMAGEDEF, a <see cref="DxfRasterVariables"/> for a RASTERVARIABLES, a <see cref="DxfWipeoutVariables"/> for a WIPEOUTVARIABLES, a <see cref="DxfDrawOrderTable"/> for a
        /// SORTENTSTABLE, a <see cref="DxfDimAssoc"/> for a DIMASSOC; else one of no class of its own.
        /// </summary>
        internal static DxfDBObject OfObject(DxfItem item)
        {
            if (item.Wrapper is DxfDBObject kept)
            {
                return kept;
            }

            DxfDBObject made;

            switch (item.Type)
            {
                case "DICTIONARY":
                case "ACDBDICTIONARYWDFLT":
                    made = new DxfDBDictionary(item);
                    break;
                case "XRECORD":
                    made = new DxfXrecord(item);
                    break;
                case "GROUP":
                    made = new DxfGroup(item);
                    break;
                case "LAYOUT":
                    made = new DxfLayout(item);
                    break;
                case "PLOTSETTINGS":
                    made = new DxfPlotSettings(item);
                    break;
                case "MLEADERSTYLE":
                    made = new DxfMLeaderStyle(item);
                    break;
                case "TABLESTYLE":
                    made = new DxfTableStyle(item);
                    break;
                case "FIELD":
                    made = new DxfField(item);
                    break;
                case "MLINESTYLE":
                    made = new DxfMlineStyle(item);
                    break;
                case "SUN":
                    made = new DxfSun(item);
                    break;
                case "GEODATA":
                    made = new DxfGeoData(item);
                    break;
                case "DATALINK":
                    made = new DxfDataLink(item);
                    break;
                case "IMAGEDEF":
                    made = new DxfRasterImageDef(item);
                    break;
                case "PDFDEFINITION":
                    made = new DxfPdfDefinition(item);
                    break;
                case "RASTERVARIABLES":
                    made = new DxfRasterVariables(item);
                    break;
                case "WIPEOUTVARIABLES":
                    made = new DxfWipeoutVariables(item);
                    break;
                case "SORTENTSTABLE":
                    made = new DxfDrawOrderTable(item);
                    break;
                case "DIMASSOC":
                    made = new DxfDimAssoc(item);
                    break;
                case "SPATIAL_FILTER":
                    made = new DxfSpatialFilter(item);
                    break;
                default:
                    made = new DxfUnknownObject(item);
                    break;
            }

            return (DxfDBObject)item.KeepWrapper(made);
        }

        /// <summary>
        /// Gets or sets the extended data of the object, as AutoCAD's <c>XData</c> does: each application's data opened by its
        /// name in a group 1001, then its groups 1000 to 1071, as the file writes them.
        /// </summary>
        /// <value>
        /// <para>
        /// Get, every application's data in the order of the record, empty where it has none, a new list on each call. The
        /// texts of an application's name (1001), a string (1000) and a layer's name (1003) have their escapes read as letters,
        /// as a layer's name has: a letter the file's code page has not, written as <c>\U+0110</c>, comes back as the letter it
        /// was set as.
        /// </para>
        /// <para>
        /// Set, as AutoCAD sets it: each application named in the groups given has its data replaced by what follows its 1001,
        /// and an application given with nothing after its 1001 has its data taken out; the data of the applications not named
        /// is kept. <c>new[] { new DxfTypedValue(1001, "GHPROBE"), new DxfTypedValue(1000, "B-12"), new DxfTypedValue(1040, "2.5") }</c>
        /// gives the application GHPROBE a text and a real. An application the file's table of applications does not list is
        /// added to it, as AutoCAD registers one. Data the same as the object has changes nothing.
        /// </para>
        /// <para>
        /// The data given in one setting is limited to 16 383 <c>xdsize</c> units, as AutoCAD limits what one <c>entmod</c>
        /// gives (a string of 250 letters costs 503, a 1001 3, a real 9): the applications set in one call, together, of 16 383
        /// units are taken, and of 16 384 refused, where AutoCAD says "Too much extended object data - ignored" and leaves the
        /// object as it was. Here the setter throws an <see cref="ArgumentException"/> and leaves it as it was. The limit is on
        /// the call, not on what the object holds after it, as AutoCAD 2021 measured: an application of 32 strings of 250
        /// (16 099 units) is taken, and a second one of 2 strings of 250 set after it is taken too, leaving 17 108 units on the
        /// object. An application given twice in one call counts as its last copy. An application given again with the data
        /// the object already has is not counted: that is this library's choice, not measured in AutoCAD 2021. Data a file
        /// already holds above the limit is read and kept as it is, and the library's own copies and moves of it do not
        /// refuse it.
        /// </para>
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when the groups set are null.</exception>
        /// <exception cref="ArgumentException">Thrown when the groups set do not begin with a 1001, have a code outside 1000 to
        /// 1071, name an application with no name, or give data of more than 16 383 <c>xdsize</c> units in one
        /// setting.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the object is model or paper space of a file that has no record of it, as one of R12 with no
        /// block of it; an erased record or object; or a vertex or an attribute that was erased on its own.</exception>
        public IReadOnlyList<DxfTypedValue> XData
        {
            get
            {
                if (_item == null)
                {
                    return (
                        PendingXData.TryGetValue(this, out List<DxfTypedValue> pending)
                            ? pending
                            : new List<DxfTypedValue>()
                    ).AsReadOnly();
                }

                return _item.File.XDataOf(_item);
            }
            set => WriteXData(value, true);
        }

        /// <summary>
        /// Writes extended data application by application, as <see cref="XData"/> does. When <paramref name="validate"/> is
        /// true (the public setter), checks DXF extended-data group codes, leading 1001, and for each application changed or
        /// added by the caller checks its APPID name and balanced 1002 braces, and checks the 16 383 xdsize-unit cap on those
        /// applications together, as one AutoCAD <c>entmod</c> does, not on the merged data; when false (the library's own
        /// rewrites and copies of file-read data), preserves pre-existing file data such as an unmatched 1002 '{' that AutoCAD
        /// 2021 opens.
        /// </summary>
        internal void WriteXData(IReadOnlyList<DxfTypedValue> value, bool validate)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            // The data it has changes nothing, whatever the file holds, an application of no name among it.
            if (SameData(value, XData))
            {
                return;
            }

            List<KeyValuePair<string, List<DxfTypedValue>>> merged = Applications(XData, null);
            List<KeyValuePair<string, List<DxfTypedValue>>> given = Applications(
                value,
                validate ? nameof(value) : null,
                false
            );

            // The data the call sets, each application once as its last copy in the call stands, for the size check.
            var set = new List<KeyValuePair<string, List<DxfTypedValue>>>();

            foreach (KeyValuePair<string, List<DxfTypedValue>> application in given)
            {
                int at = merged.FindIndex(a =>
                    string.Equals(a.Key, application.Key, StringComparison.OrdinalIgnoreCase)
                );

                if (application.Value.Count == 1)
                {
                    if (validate && application.Key.Length == 0)
                    {
                        throw new ArgumentException(
                            "The group 1001 that opens an application's extended data names it, and this one names none.",
                            nameof(value)
                        );
                    }

                    merged.RemoveAll(a => string.Equals(a.Key, application.Key, StringComparison.OrdinalIgnoreCase));
                    set.RemoveAll(a => string.Equals(a.Key, application.Key, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    bool unchanged = at >= 0 && SameData(application.Value, merged[at].Value);

                    if (validate && !unchanged)
                    {
                        CheckApplication(application.Key, application.Value, nameof(value));
                    }

                    if (!unchanged)
                    {
                        set.RemoveAll(a => string.Equals(a.Key, application.Key, StringComparison.OrdinalIgnoreCase));
                        set.Add(application);
                    }

                    if (at >= 0)
                    {
                        merged[at] = application;

                        // A file may hold the application again further on, a copy AutoCAD would take in the place of this one.
                        for (int k = merged.Count - 1; k > at; k--)
                        {
                            if (string.Equals(merged[k].Key, application.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                merged.RemoveAt(k);
                            }
                        }
                    }
                    else
                    {
                        merged.Add(application);
                    }
                }
            }

            var groups = new List<DxfTypedValue>();

            foreach (KeyValuePair<string, List<DxfTypedValue>> application in merged)
            {
                groups.AddRange(application.Value);
            }

            long setSize = 0;

            foreach (KeyValuePair<string, List<DxfTypedValue>> application in set)
            {
                setSize += XDataSize(application.Value);
            }

            if (validate && setSize > MaxXDataSize)
            {
                throw new ArgumentException(
                    "Extended data is limited to "
                        + MaxXDataSize.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " xdsize units in the data of one setting, as AutoCAD 2021 limits it.",
                    nameof(value)
                );
            }

            if (_item == null)
            {
                if (HasNoRecord)
                {
                    throw new InvalidOperationException(
                        "The "
                            + GetType().Name
                            + " has no record in its file to hold extended data: a file of R12 with no block of model or paper space has none."
                    );
                }

                PendingXData.Remove(this);
                PendingXData.Add(this, groups);
                return;
            }

            _item.File.SetXData(_item, groups);
        }

        /// <summary>
        /// Gets the extended data of one application, as AutoCAD's <c>GetXDataForApplication</c> does: its 1001 and the groups
        /// after it up to the next application's.
        /// </summary>
        /// <param name="applicationName">The name of the application, letters of either case the same.</param>
        /// <returns>The application's groups, its 1001 first; null where the object has no data of it.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the name is null.</exception>
        public IReadOnlyList<DxfTypedValue> GetXDataForApplication(string applicationName)
        {
            if (applicationName == null)
            {
                throw new ArgumentNullException(nameof(applicationName));
            }

            // None at all is told without reading the record into its groups: the annotative mark is asked of every INSERT
            // drawn.
            if (_item != null && !_item.File.HasXData(_item))
            {
                return null;
            }

            foreach (KeyValuePair<string, List<DxfTypedValue>> application in Applications(XData, null))
            {
                if (string.Equals(application.Key, applicationName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return application.Value.AsReadOnly();
                }
            }

            return null;
        }

        /// <summary>
        /// Erases the object from its file, as AutoCAD's <c>Erase</c> does: an entity is taken out of its block with every
        /// record of it, as <see cref="DxfEntity.Erase"/> says; a layer, a linetype, a text style or a block nothing uses out of
        /// its table, as their own <c>Erase</c> says; an XRECORD (<see cref="DxfXrecord"/>), a GROUP (<see cref="DxfGroup"/>)
        /// and a GEODATA (<see cref="DxfGeoData"/>) with the entry of the dictionary that names it.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the object is in no file, or is erased.</exception>
        /// <exception cref="NotSupportedException">Thrown for an object not erased yet: a table, a dictionary, a layout.</exception>
        public virtual void Erase()
        {
            throw new NotSupportedException(
                "A "
                    + GetType().Name
                    + " is not erased yet: entities, layers, linetypes, blocks, XRECORDs and GROUPs are."
            );
        }

        /// <summary>
        /// Takes away what the object holds of its own over its style, as AutoCAD's <c>SetFromStyle</c>, so that it is drawn as
        /// its style draws it: a dimension and a leader lose their overrides of the dimension style (the list DSTYLE of their
        /// extended data of ACAD), a <see cref="DxfDimension"/> of <c>Dimasz</c> 4.5 of its own over a style of 3.5 reading
        /// 3.5 again; a <see cref="DxfMLeader"/> takes the values of its multileader style, as its own
        /// <see cref="DxfMLeader.SetFromStyle"/> says; a <see cref="DxfTable"/> loses its own overrides and its cells', as its own
        /// <see cref="DxfTable.SetFromStyle"/> says. An object of no style changes nothing.
        /// </summary>
        /// <returns>Whether the object has a style it is set from, as AutoCAD answers: true for a table, and for a dimension, a
        /// leader and a multileader of a style its drawing has (for a copy in no file, the drawing it was copied from); false,
        /// and nothing changed, for one of a style its drawing has not, or in no drawing, and for every other object.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the object has overrides to take away and is an erased table, record or object, or a vertex or
        /// an attribute that was erased on its own.</exception>
        public virtual bool SetFromStyle() => false;

        /// <summary>
        /// Puts an object made in code in this one's place in the drawing, as AutoCAD's <c>HandOverTo</c> hands an object's id
        /// over: the new object's records written where this one's stand, in its block and at its place among the block's
        /// entities, with this one's handle, owner and reactors, so that what pointed at this one points at the new one; this
        /// one is in no file from then on, a copy of what it was with no handle and no owner, to be appended again or let go.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A LINE handed over to a <c>new DxfCircle(centre, normal, 5)</c> on the layer holes is that circle under the LINE's
        /// handle: a GROUP that held the line holds the circle, and the circle is on holes in its own colour, as made. The new
        /// object is written as <see cref="DxfBlockTableRecord.AppendEntity"/> writes one, its layer added to the table where
        /// the table has none of it and what it brings from another drawing copied with it; a record that follows it, as a
        /// VERTEX, is given a handle of its own and owned by the handle it takes. The records that followed this one, as the
        /// vertices of a POLYLINE, go, their handles not given again.
        /// </para>
        /// <para>
        /// A copy of an annotative entity that carries its original's contexts (<see cref="DxfEntity.Clone"/>) is given them
        /// as <see cref="DxfBlockTableRecord.AppendEntity"/> gives them, where this one's extension dictionary is not kept; kept,
        /// that dictionary stands for the copy's, its contexts those this one had, or none, as AutoCAD 2021 writes it: a LINE
        /// handed over to the copy of a TEXT shown at (11, 12) at 1:1 beside its default of 1:2 at (40, 12) is that TEXT shown at
        /// (11, 12) at both, its dictionary not kept, and at (40, 12) at none, kept (check D35d). Kept, the extended data of
        /// this one replaces the new object's where this one has some; where it has none, the new object keeps its own, its
        /// AcadAnnotative among it, as AutoCAD 2021 keeps it.
        /// </para>
        /// <para>
        /// Kept, the dictionary's contexts are not converted, as AutoCAD 2021 converts none, and those of another kind of entity
        /// are refused: AutoCAD crashed reading its own drawings of a TEXT handed over to an MTEXT, an MTEXT to a TEXT, an INSERT
        /// to a TEXT and a TEXT to an INSERT, each keeping its dictionary (check D35e). A TEXT, an ATTDEF and an ATTRIB take one
        /// another's contexts, which AutoCAD read; an MTEXT and an INSERT their own; an entity never annotative, as a LINE, any;
        /// a dimension, a leader, a multileader, a tolerance and a hatch those of their own class alone.
        /// </para>
        /// <para>
        /// Entities alone hand their place over: a record of a table, a dictionary and the other objects of the OBJECTS section
        /// are refused, as is a VERTEX or an ATTRIB, which belongs to the entity it follows.
        /// </para>
        /// </remarks>
        /// <param name="newPointer">The object to take the place: an entity made in code, or copied, and in no file.</param>
        /// <param name="keepXData">Whether the new object takes this one's extended data, which then replaces its own where this
        /// one has some; false keeps the new object's own.</param>
        /// <param name="keepExtensionDictionary">Whether the new object takes this one's extension dictionary; false takes the
        /// dictionary out of the drawing, with what it holds.</param>
        /// <exception cref="ArgumentNullException">Thrown when the new object is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the new object is this one, is in a file already or erased, or is one
        /// this drawing's version cannot hold, as <see cref="DxfBlockTableRecord.AppendEntity"/> refuses it; or when the
        /// extension dictionary is kept and holds contexts of a kind the new object does not take, as a TEXT's handed over to
        /// an MTEXT; nothing is written then.</exception>
        /// <exception cref="InvalidOperationException">Thrown when this object is in no file, or is erased.</exception>
        /// <exception cref="NotSupportedException">Thrown when either object is not an entity, or this one follows another.</exception>
        public void HandOverTo(DxfDBObject newPointer, bool keepXData, bool keepExtensionDictionary)
        {
            if (newPointer == null)
            {
                throw new ArgumentNullException(nameof(newPointer));
            }

            if (ReferenceEquals(newPointer, this))
            {
                throw new ArgumentException(
                    "An object hands its place over to another, not to itself.",
                    nameof(newPointer)
                );
            }

            DxfFile file = InFile("hand its place over");

            if (!(this is DxfEntity entity) || !(newPointer is DxfEntity made))
            {
                throw new NotSupportedException(
                    "An entity hands its place over to another entity; a "
                        + GetType().Name
                        + " and a "
                        + newPointer.GetType().Name
                        + " are not handed over yet."
                );
            }

            if (_item.Parent != null)
            {
                throw new NotSupportedException(
                    "A " + _item.Type + " belongs to the entity it follows, and does not hand its place over."
                );
            }

            if (newPointer.IsResident || newPointer.IsErased)
            {
                throw new ArgumentException(
                    "The object to take the place is to be in no file: the " + newPointer + " is in one, or erased.",
                    nameof(newPointer)
                );
            }

            // AutoCAD 2021 keeps the contexts unconverted, and crashes reading a drawing of those of another kind (check D35e).
            string foreign = keepExtensionDictionary ? ForeignContext(made) : null;
            Guard.Argument(
                foreign == null,
                nameof(newPointer),
                "The "
                    + _item.Type
                    + " "
                    + (_item.Handle ?? string.Empty)
                    + " holds contexts of the kind "
                    + foreign
                    + ", which the "
                    + made.Item.Type
                    + " taking its place does not take: AutoCAD 2021 keeps them as they are and crashes reading the drawing. Hand the place over keeping no extension dictionary, and the new entity writes contexts of its own."
            );

            made.Appending(entity.Owner as DxfBlockTableRecord);

            // The contexts a copy carries are written as AppendEntity writes them where this one's extension dictionary is not
            // kept; kept, it stands for the copy's, as AutoCAD 2021 writes it (check D35d).
            List<KeyValuePair<int, List<KeyValuePair<string, DxfItem>>>> carried = made.TakeCopiedContexts(file);
            DxfFile origin = made.Item.File.Origin;
            bool crossed =
                made is DxfAttributeDefinition definition && definition.CrossesTo(entity.Owner as DxfBlockTableRecord);
            DxfItem item = _item;
            DxfItem snapshot = file.CopyOf(item);
            // The data of a body is under the handle, which goes to the other: this object keeps it for a place of its own.
            byte[] sab = (this as DxfUnknownEntity)?.StoredSab();
            file.HandOver(item, made.Item, keepXData, keepExtensionDictionary);
            item.ReplaceWrapper(made);
            made.Bind(item);
            Bind(snapshot);

            if (sab != null)
            {
                // Forgotten, not only taken out: the handle is the other object's now, and erasing and unerasing that one
                // would bring this body's record back under it.
                file.ForgetAcisData(item.Handle);

                ((DxfUnknownEntity)this).Carry(sab, file.Version);
            }

            (made as DxfUnknownEntity)?.Appended(false);

            if (!keepExtensionDictionary)
            {
                WriteCopiedContexts(item, carried, origin);
            }

            if (crossed)
            {
                ((DxfDBText)made).Realign();
            }

            GeometryHelperLog.Info(
                "DxfDatabase: the "
                    + item.Type
                    + " "
                    + (item.Handle ?? string.Empty)
                    + " took the place of a "
                    + snapshot.Type
                    + "."
            );
        }

        /// <summary>Whether two runs of extended data are the same, group for group, code and text.</summary>
        private static bool SameData(IReadOnlyList<DxfTypedValue> a, IReadOnlyList<DxfTypedValue> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].TypeCode != b[i].TypeCode || !string.Equals(a[i].Value, b[i].Value, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private const int MaxXDataSize = 16383;

        /// <summary>Whether a DXF group code is a valid extended-data code as AutoCAD 2021 accepts it.</summary>
        private static bool IsValidXDataCode(int code) =>
            (code >= 1000 && code <= 1005)
            || (code >= 1010 && code <= 1013)
            || (code >= 1020 && code <= 1023)
            || (code >= 1030 && code <= 1033)
            || (code >= 1040 && code <= 1042)
            || code == 1070
            || code == 1071;

        /// <summary>
        /// The size AutoCAD 2021 reports via <c>(xdsize)</c> for an object's extended data against its 16 383 xdsize-unit
        /// DXF limit (UTF-16 strings count <c>2 * length + 3</c>; per-code costs measured in AutoCAD 2021 <c>accoreconsole</c>).
        /// </summary>
        private static long XDataSize(IReadOnlyList<DxfTypedValue> groups)
        {
            long size = 0;

            foreach (DxfTypedValue group in groups)
            {
                int code = group.TypeCode;

                if (code == 1000)
                {
                    size += 2L * group.Value.Length + 3;
                }
                else if (code == 1001 || code == 1003 || code == 1070)
                {
                    size += 3;
                }
                else if (code == 1002)
                {
                    size += 2;
                }
                else if (code == 1004)
                {
                    size += (group.Value.Trim().Length + 1L) / 2 + 2;
                }
                else if (code == 1005 || (code >= 1010 && code <= 1013) || (code >= 1040 && code <= 1042))
                {
                    size += 9;
                }
                else if ((code >= 1020 && code <= 1023) || (code >= 1030 && code <= 1033))
                {
                    size += 8;
                }
                else if (code == 1071)
                {
                    size += 5;
                }
            }

            return size;
        }

        /// <summary>Checks one application's APPID name and balanced 1002 '{'/'}' control strings.</summary>
        private static void CheckApplication(string name, IReadOnlyList<DxfTypedValue> groups, string parameter)
        {
            if (name.Length == 0)
            {
                throw new ArgumentException(
                    "The group 1001 that opens an application's extended data names it, and this one names none.",
                    parameter
                );
            }

            DxfSymbolTable.CheckName(name, parameter);
            int braceDepth = 0;

            for (int i = 1; i < groups.Count; i++)
            {
                if (groups[i].TypeCode != 1002)
                {
                    continue;
                }

                string control = groups[i].Value.Trim();

                if (control == "{")
                {
                    braceDepth++;
                }
                else if (control == "}")
                {
                    if (braceDepth == 0)
                    {
                        throw new ArgumentException("Extended data has an unmatched '}' in group 1002.", parameter);
                    }

                    braceDepth--;
                }
                else
                {
                    throw new ArgumentException(
                        "Extended data group 1002 must be '{' or '}': '" + groups[i].Value + "' is neither.",
                        parameter
                    );
                }
            }

            if (braceDepth != 0)
            {
                throw new ArgumentException("Extended data has an unmatched '{' in group 1002.", parameter);
            }
        }

        /// <summary>The data of extended data, application by application, each with its 1001 first; checked where a parameter is named.</summary>
        internal static List<KeyValuePair<string, List<DxfTypedValue>>> Applications(
            IReadOnlyList<DxfTypedValue> groups,
            string parameter,
            bool checkApplications = true
        )
        {
            var applications = new List<KeyValuePair<string, List<DxfTypedValue>>>();
            List<DxfTypedValue> current = null;

            foreach (DxfTypedValue group in groups)
            {
                if (group.Value == null || !IsValidXDataCode(group.TypeCode))
                {
                    if (parameter == null)
                    {
                        continue;
                    }

                    throw new ArgumentException(
                        "Extended data uses only DXF extended-data group codes: " + group + " is not one.",
                        parameter
                    );
                }

                if (group.TypeCode == 1001)
                {
                    string name = group.Value.Trim();
                    current = new List<DxfTypedValue> { group };
                    applications.Add(new KeyValuePair<string, List<DxfTypedValue>>(name, current));
                    continue;
                }

                if (current == null)
                {
                    if (parameter == null)
                    {
                        continue;
                    }

                    throw new ArgumentException(
                        "Extended data begins with a group 1001 that names its application: "
                            + group
                            + " stands before any.",
                        parameter
                    );
                }

                current.Add(group);
            }

            if (parameter != null && checkApplications)
            {
                foreach (KeyValuePair<string, List<DxfTypedValue>> application in applications)
                {
                    CheckApplication(application.Key, application.Value, parameter);
                }
            }

            return applications;
        }
    }
}
