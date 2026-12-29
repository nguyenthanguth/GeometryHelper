using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GeometryHelper.Dxf
{
    internal sealed partial class DxfFile
    {
        #region Dynamic blocks of a drawing inserted

        // The entries of an extension dictionary copied: those that make a block dynamic, and the one that makes an anonymous
        // block or an INSERT stand for a dynamic block.
        private static readonly string[] DefinitionEntries =
        {
            "ACAD_ENHANCEDBLOCK",
            "AcDbDynamicBlockRoundTripPurgePreventer",
        };
        private static readonly string[] RepresentationEntries = { "AcDbBlockRepresentation" };

        // The applications of the extended data of a dynamic block's record, and of an anonymous block standing for one.
        private static readonly string[] DefinitionData =
        {
            "AcDbDynamicBlockTrueName",
            "AcDbDynamicBlockGUID",
            "AcDbBlockRepETag",
        };
        private static readonly string[] RepresentationData = { "AcDbBlockRepBTag" };

        /// <summary>
        /// While <c>DxfDatabase.Insert</c> copies another drawing into this one, or <c>WblockCloneObjects</c> copies entities of
        /// another into it, the entities and blocks it copied, for <see cref="CopyDynamicBlocks(DxfFile, InsertCopies)"/>; null
        /// at any other time.
        /// </summary>
        internal InsertCopies Copies { get; set; }

        /// <summary>
        /// While <c>DxfDatabase.WblockCloneObjects</c> copies entities into this drawing from another, the entities of the blocks the
        /// copies bring (each of the other drawing, with its copy), for <see cref="CopyExtensionEntries"/>; null at any other time.
        /// </summary>
        internal List<KeyValuePair<DxfItem, DxfItem>> BroughtEntities { get; set; }

        /// <summary>
        /// Whether this drawing keeps a dynamic block copied into it dynamic: one of R2000 (AC1015) or later, with objects and
        /// handles. AutoCAD 2021 keeps a dynamic block brought into a drawing older than R2010 dynamic, and saves it there under
        /// an anonymous name with its true name beside it.
        /// </summary>
        internal bool KeepsDynamicBlocks => Supports(1015) && HoldsObjects && UsesHandles();

        /// <summary>
        /// The dynamic block of the other drawing an INSERT of it places through an anonymous block standing for it, the 1005 of
        /// that block's AcDbBlockRepBTag naming its record, as <c>DxfBlockReference.DynamicBlockTableRecord</c> finds it; null
        /// where the INSERT places a named block or a block that stands for none. The dynamic block an INSERT places, itself or
        /// so, is noted in <see cref="Copies"/> (<see cref="InsertCopies.Dynamic"/>). The blocks are found by name and by handle
        /// through the other drawing's block table, which reads them once, not once for each call.
        /// </summary>
        private DxfFileBlock DynamicBlockPlaced(DxfFile origin, Rec insert)
        {
            DxfFileBlock block = origin.BlockDrawnBy(insert);
            DxfBlockTable table = origin.Database?.BlockTable;

            if (block == null || table == null || !table.Has(block.Name))
            {
                return null;
            }

            DxfBlockTableRecord record = table[block.Name];

            if (record.KeepsDynamicData)
            {
                Placed(record.Name);
                return null;
            }

            IReadOnlyList<DxfTypedValue> tags = IsAnonymous(block.Name)
                ? record.GetXDataForApplication("AcDbBlockRepBTag")
                : null;
            string tag = null;

            foreach (DxfTypedValue group in tags ?? new DxfTypedValue[0])
            {
                if (group.TypeCode == 1005)
                {
                    tag = group.Value;
                    break;
                }
            }

            DxfBlockTableRecord dynamic = tag == null ? null : table.ByHandle(tag);

            if (
                dynamic == null
                || !dynamic.KeepsDynamicData
                || !origin.Blocks.TryGetValue(dynamic.Name, out DxfFileBlock brought)
            )
            {
                return null;
            }

            Placed(dynamic.Name);
            return brought;

            void Placed(string name)
            {
                if (!Copies.Dynamic.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                {
                    Copies.Dynamic.Add(name);
                }
            }
        }

        /// <summary>
        /// Copies what makes the dynamic blocks of another drawing dynamic into this one, after <c>DxfDatabase.Insert</c> or
        /// <c>WblockCloneObjects</c> copied its entities and blocks (<paramref name="copies"/>), as AutoCAD's insert keeps it:
        /// the extended data of each dynamic block copied (its true name, GUID and tags) and the entries ACAD_ENHANCEDBLOCK (the
        /// evaluation graph with its nodes) and AcDbDynamicBlockRoundTripPurgePreventer of its extension dictionary, with
        /// ACAD_ASSOCNETWORK where it holds constraints alone (<see cref="DxfBlockConstraints.Adopt"/>); the
        /// extended data AcDbBlockRepBTag and the entry AcDbBlockRepresentation of each copy of an anonymous block that stands
        /// for one; and the entry
        /// AcDbBlockRepresentation (the representation data and the cache of the values) of each INSERT copied that stands for
        /// one. Each object comes with every object it owns, given a handle of its own here, in the order the other drawing owns
        /// them, once for each owner here; every handle among them names the copy of what it named: an object copied with it,
        /// an entity copied, the block copied or this drawing's own of the name, a record of a table of the same name, else
        /// null (0). A dynamic block of a name this drawing has is this drawing's own: what stands for it stands for this
        /// drawing's where that is dynamic, else comes static. The classes of the objects are listed and the applications of
        /// their extended data registered. Nothing in a drawing older than R2000, which holds no objects for it,
        /// nor where the other drawing has none.
        /// </summary>
        internal void CopyDynamicBlocks(DxfFile origin, InsertCopies copies)
        {
            DxfDatabase source = origin.Database;
            DxfDatabase target = Database;

            if (source == null || target == null || !KeepsDynamicBlocks)
            {
                return;
            }

            // The block records of the other drawing by handle, each with the record here its pointers name (the copy of an
            // anonymous block, which the call copies once); and those of its dynamic blocks with the record here dynamic in its place.
            // WblockCloneObjects, which may copy one INSERT at a time from a drawing of thousands of blocks, gives those its
            // copies brought and the dynamic blocks they place, in the order of their handles; a pointer to any other block is
            // taken to the block of its name here, as a record of a table is.
            List<DxfBlockTableRecord> blocks = copies.BringsDynamicBlocks
                ? Named(source, copies)
                : new List<DxfBlockTableRecord>(source.BlockTable);

            if (!blocks.Exists(b => b.KeepsDynamicData))
            {
                return;
            }

            var records = new Dictionary<ulong, string>();
            var dynamic = new Dictionary<ulong, string>();

            foreach (DxfBlockTableRecord block in blocks)
            {
                bool copied = copies.Blocks.TryGetValue(block.Name, out List<string> names);
                string name = copied ? names[0] : block.Name;

                if (
                    !TryHex(block.Handle ?? string.Empty, out ulong handle)
                    || handle == 0
                    || (!copied && IsAnonymous(block.Name))
                    || !target.BlockTable.Has(name)
                )
                {
                    continue;
                }

                DxfBlockTableRecord here = target.BlockTable[name];
                records[handle] = here.Handle;

                if (block.KeepsDynamicData && (copied || here.KeepsDynamicData))
                {
                    dynamic[handle] = here.Handle;
                }
            }

            if (dynamic.Count == 0)
            {
                return;
            }

            // The records of the tables and the objects of the other drawing are read once for the pointers taken by name.
            HoldTableNames();

            try
            {
                CopyDynamicBlocks(origin, copies, blocks, records, dynamic);
            }
            finally
            {
                ReleaseTableNames();
            }
        }

        /// <summary>
        /// The blocks of the other drawing <c>WblockCloneObjects</c> copied and the dynamic blocks its INSERTs place
        /// (<see cref="InsertCopies.Dynamic"/>), each once, in the order of their handles, then of their names.
        /// </summary>
        private static List<DxfBlockTableRecord> Named(DxfDatabase source, InsertCopies copies)
        {
            var blocks = new List<DxfBlockTableRecord>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string name in copies.Blocks.Keys.Concat(copies.Dynamic))
            {
                if (source.BlockTable.Has(name) && seen.Add(name))
                {
                    blocks.Add(source.BlockTable[name]);
                }
            }

            blocks.Sort(
                (a, b) =>
                {
                    TryHex(a.Handle ?? string.Empty, out ulong x);
                    TryHex(b.Handle ?? string.Empty, out ulong y);
                    int byHandle = x.CompareTo(y);
                    return byHandle != 0 ? byHandle : string.CompareOrdinal(a.Name, b.Name);
                }
            );

            return blocks;
        }

        /// <summary>
        /// Copies what makes the dynamic blocks of the other drawing dynamic, as <see cref="CopyDynamicBlocks(DxfFile, InsertCopies)"/>
        /// says, given its blocks, the records here its block records are taken to, and those of its dynamic blocks.
        /// </summary>
        private void CopyDynamicBlocks(
            DxfFile origin,
            InsertCopies copies,
            List<DxfBlockTableRecord> blocks,
            Dictionary<ulong, string> records,
            Dictionary<ulong, string> dynamic
        )
        {
            DxfDatabase source = origin.Database;
            DxfDatabase target = Database;
            var units = new List<Unit>();
            var none = new Dictionary<ulong, string>();
            var shapes = new Dictionary<ulong, long>();

            // Each copy of a block that is dynamic, or stands for one that is dynamic here.
            foreach (DxfBlockTableRecord block in blocks)
            {
                if (
                    !copies.Blocks.TryGetValue(block.Name, out List<string> names)
                    || !TryHex(block.Handle ?? string.Empty, out ulong handle)
                )
                {
                    continue;
                }

                bool definition = dynamic.ContainsKey(handle);
                string stood = definition ? null : origin.Represented(block.Item);

                ulong stoodFor = 0;

                if (!definition && (stood == null || !TryHex(stood, out stoodFor) || !dynamic.ContainsKey(stoodFor)))
                {
                    continue;
                }

                // What a copy of an anonymous block is drawn like is what the other drawing drew, which its definition here may
                // give otherwise: a set changes what was brought, as AutoCAD 2021 changes it, rather than drawing it anew.
                if (!definition && target.BlockTable.ByHandle(dynamic[stoodFor]) is DxfBlockTableRecord standing)
                {
                    if (!shapes.TryGetValue(stoodFor, out long shape))
                    {
                        shapes.Add(stoodFor, shape = DxfDynamicBlockRepresentation.ShapeOf(standing));
                    }

                    foreach (string name in names)
                    {
                        if (target.BlockTable.Has(name))
                        {
                            BlocksLeftOtherwise[target.BlockTable[name].Handle] = shape;
                        }
                    }
                }

                var data = new List<DxfTypedValue>();

                foreach (string application in definition ? DefinitionData : RepresentationData)
                {
                    foreach (DxfTypedValue group in block.GetXDataForApplication(application) ?? new DxfTypedValue[0])
                    {
                        data.Add(
                            group.TypeCode == 1005
                                ? new DxfTypedValue(1005, Mapped(group.Value, none, none, records, origin, copies))
                                : group
                        );
                    }
                }

                string xdictionary = origin.Xdictionary(block.Item);
                string[] entries = definition ? DefinitionEntries : RepresentationEntries;

                DxfItem held = NetworkHeld(origin, origin.ObjectItem(xdictionary));

                if (held != null && DxfBlockConstraints.GoesWithBlock(origin, held))
                {
                    entries = entries.Append(DxfConstraintSheet.Entry).ToArray();
                }

                foreach (string name in names)
                {
                    DxfBlockTableRecord here = target.BlockTable[name];

                    if (data.Count > 0)
                    {
                        here.WriteXData(data, false);
                    }

                    Plan(origin, xdictionary, here.Item, entries, units);

                    if (held != null && !Supports(1024))
                    {
                        KeepVertexIds(here);
                    }
                }
            }

            // Each INSERT copied that stands for a block dynamic here, in the order of the copies.
            var inserts = new List<KeyValuePair<ulong, string>>(copies.Entities);
            inserts.Sort(
                (a, b) =>
                {
                    TryHex(a.Value, out ulong x);
                    TryHex(b.Value, out ulong y);
                    int byCopy = x.CompareTo(y);
                    return byCopy != 0 ? byCopy : a.Key.CompareTo(b.Key);
                }
            );

            foreach (KeyValuePair<ulong, string> copy in inserts)
            {
                DxfItem was = source.ItemByHandle(copy.Key.ToString("X", CultureInfo.InvariantCulture));
                string stood = was == null || was.Type != "INSERT" ? null : origin.Represented(was);
                DxfItem now =
                    stood != null && TryHex(stood, out ulong of) && dynamic.ContainsKey(of)
                        ? target.ItemByHandle(copy.Value)
                        : null;

                if (now != null && !now.IsRemoved)
                {
                    Plan(origin, origin.Xdictionary(was), now, RepresentationEntries, units);
                }
            }

            int written = WriteUnits(origin, copies, records, units, out int nulled);

            // The constraints of each block are one of the networks this drawing's own lists, and what they hold names them.
            foreach (Unit unit in units)
            {
                if (
                    NetworkHeld(origin, unit.Root) is DxfItem network
                    && TryHex(network.Handle, out ulong was)
                    && unit.Made.TryGetValue(was, out string made)
                )
                {
                    DxfBlockConstraints.Adopt(this, ObjectItem(made));
                }
            }

            GeometryHelperLog.Info(
                "DxfFile: "
                    + dynamic.Count.ToString(CultureInfo.InvariantCulture)
                    + " dynamic blocks of the drawing inserted stay dynamic, with "
                    + written.ToString(CultureInfo.InvariantCulture)
                    + " objects copied."
            );

            if (nulled > 0)
            {
                GeometryHelperLog.Debug(
                    "DxfFile: "
                        + nulled.ToString(CultureInfo.InvariantCulture)
                        + " handles of the dynamic blocks' objects copied named nothing copied nor of a name here, and are null."
                );
            }
        }

        // A DWG older than R2010 has no identifier of a vertex in a LWPOLYLINE: AutoCAD 2021 keeps them in a record of the
        // polyline, as a drawing made into such a version holds them, without which the DWG writer leaves the constraints of
        // the block out.
        private static void KeepVertexIds(DxfBlockTableRecord block)
        {
            foreach (DxfPolyline polyline in block.OfType<DxfPolyline>().ToList())
            {
                int[] ids = polyline.VertexIds();

                if (
                    Array.TrueForAll(ids, id => id == 0)
                    || DxfDynamicProperties.Entry(polyline.ExtensionDictionary, "ACAD_XREC_ROUNDTRIP") != null
                )
                {
                    continue;
                }

                polyline.CreateExtensionDictionary();
                polyline.ExtensionDictionary.Add("ACAD_XREC_ROUNDTRIP", "XRECORD", b =>
                {
                    b.Group(100, "AcDbXrecord");
                    b.Group(280, "1");
                    b.Group(102, "VERTEXIDENTIFIER");

                    foreach (string bytes in DxfVersionConverter.IdentifierBytes(ids))
                    {
                        b.Group(310, bytes);
                    }
                });
            }
        }

        /// <summary>The network of constraints an extension dictionary holds; null where it holds none.</summary>
        private static DxfItem NetworkHeld(DxfFile origin, DxfItem extension)
        {
            return Held(Held(extension, "DICTIONARY"), "ACDBASSOCNETWORK");

            DxfItem Held(DxfItem dictionary, string type)
            {
                DxfItem held =
                    dictionary == null || dictionary.Type != "DICTIONARY"
                        ? null
                        : origin.ObjectItem(origin.Entry(origin.RecordAt(dictionary, 0), DxfConstraintSheet.Entry));
                return held?.Type == type ? held : null;
            }
        }

        /// <summary>
        /// Writes the objects planned for the owners here (<see cref="Plan"/>) and joins each root to its owner, as
        /// <see cref="CopyDynamicBlocks(DxfFile, InsertCopies)"/> and <see cref="CopyExtensionEntries"/> copy them; the
        /// applications of their extended data are registered and their classes listed. Gives how many objects were written,
        /// and in <paramref name="nulled"/> how many handles among them named nothing copied nor of a name here.
        /// </summary>
        private int WriteUnits(
            DxfFile origin,
            InsertCopies copies,
            Dictionary<ulong, string> records,
            List<Unit> units,
            out int nulled
        )
        {
            // The first copy of each object, what a handle of another owner's objects names.
            var first = new Dictionary<ulong, string>();

            foreach (Unit unit in units)
            {
                foreach (KeyValuePair<ulong, string> made in unit.Made)
                {
                    if (!first.ContainsKey(made.Key))
                    {
                        first.Add(made.Key, made.Value);
                    }
                }
            }

            var applications = new List<string>();
            var classes = new List<string>();
            nulled = 0;
            int written = 0;

            var fields = new List<DxfItem>();

            foreach (Unit unit in units)
            {
                foreach (DxfItem item in unit.Order)
                {
                    Rec record = CopiedObject(
                        origin,
                        item,
                        item == unit.Root ? unit.Kept : null,
                        unit.Made,
                        first,
                        records,
                        copies,
                        applications,
                        ref nulled
                    );
                    TryHex(item.Handle, out ulong was);

                    // AutoCAD 2021 reads no field of the form of R2007 in a drawing of R2004.
                    if (record.Type == "FIELD" && !Supports(1021) && origin.Supports(1021))
                    {
                        record = FieldOfR2004(record);
                    }

                    AddCopiedObject(record, unit.Made[was]);
                    written++;

                    if (record.Type == "FIELD")
                    {
                        fields.Add(ObjectItem(unit.Made[was]));
                    }

                    if (!classes.Contains(record.Type))
                    {
                        classes.Add(record.Type);
                    }
                }

                if (unit.Existing != null)
                {
                    MergeDictionary(origin, unit.Root, unit.Kept, unit.Existing, unit.Made, first);
                }
                else if (unit.Owner != null)
                {
                    TryHex(unit.Root.Handle, out ulong root);
                    SetExtensionDictionary(unit.Owner, unit.Made[root]);
                }
            }

            foreach (string application in applications)
            {
                EnsureApplication(application);
            }

            foreach (string type in classes)
            {
                origin.CopyClass(this, type);
            }

            if (fields.Count > 0)
            {
                DxfField.Register(this, fields);
            }

            return written;
        }

        // A FIELD record copied, in the form of R2004; the record itself where it is not of a shape that is known.
        private Rec FieldOfR2004(Rec record)
        {
            List<KeyValuePair<int, string>> made = DxfVersionConverter.FieldOfR2004(
                PairsOf(record).Skip(1).Select(p => new KeyValuePair<int, string>(p.Code, Text(record, p))),
                IsPadded
            );

            if (made == null)
            {
                return record;
            }

            var b = new Builder(this);
            b.Group(0, record.Type);

            foreach (KeyValuePair<int, string> group in made)
            {
                b.Group(group.Key, group.Value);
            }

            return b.Done(record.Type);
        }

        // The dictionaries of the named object dictionary whose objects an entity or a layer draws by, brought with a copy that
        // points at one. The IMAGEDEFs are brought by ImageDefBrought.
        private static readonly string[] Definitions =
        {
            "ACAD_PDFDEFINITIONS",
            "ACAD_DWFDEFINITIONS",
            "ACAD_DGNDEFINITIONS",
            "ACAD_MLINESTYLE",
            "ACAD_MLEADERSTYLE",
            "ACAD_TABLESTYLE",
            "ACAD_MATERIAL",
        };

        /// <summary>
        /// The handle here of the copy of the definition a pointer of another drawing names, brought as AutoCAD 2021's deep
        /// clone brings it (see <see cref="BringDefinition"/>): an underlay's definition, a style of multilines, multileaders
        /// or tables, a material. Null where the pointer names none of them.
        /// </summary>
        private string DefinitionBrought(DxfFile origin, string pointer)
        {
            string handle = pointer.Trim();

            return
                TryHex(handle, out ulong key)
                && key != 0
                && NamedPathIn(origin, key, out string dictionary, out string entry)
                && Array.Exists(Definitions, d => string.Equals(d, dictionary, StringComparison.OrdinalIgnoreCase))
                && origin.ObjectItem(handle) is DxfItem definition
                ? BringDefinition(origin, dictionary, entry, definition)
                : null;
        }

        /// <summary>
        /// Copies every entry of some dictionaries of the named object dictionary of another drawing that this one has none of
        /// the name of, used or not, as binding an external reference brings its styles and materials.
        /// </summary>
        internal void BringDefinitions(DxfFile origin, IEnumerable<string> dictionaries)
        {
            DxfDBDictionary theirs = origin.Database?.NamedObjectsDictionary;

            foreach (string dictionary in dictionaries)
            {
                if (theirs == null || !theirs.Contains(dictionary))
                {
                    continue;
                }

                if (!(theirs.GetAt(dictionary) is DxfDBDictionary entries))
                {
                    continue;
                }

                foreach (DxfDBDictionaryEntry entry in entries)
                {
                    if (entry.Value?.Item != null)
                    {
                        BringDefinition(origin, dictionary, entry.Key, entry.Value.Item);
                    }
                }
            }
        }

        /// <summary>
        /// The handle here of an entry of a dictionary of the named object dictionary: this drawing's of the name where there is
        /// one, else a copy of the other drawing's object with what it owns, under the same names, the dictionary made where
        /// there is none; its pointers taken to what has the same name here, and one at a block still to be copied held back
        /// for it. Null where this drawing has no named object dictionary.
        /// </summary>
        private string BringDefinition(DxfFile origin, string dictionary, string name, DxfItem definition)
        {
            DxfDBDictionary to = NamedDictionary(dictionary);

            if (to == null)
            {
                return null;
            }

            // A style of multilines that differs from the one of its name here comes under another, as AutoCAD 2021 brings it.
            string entry = name;

            if (
                MlineStyles != null
                && string.Equals(dictionary, MlineStyleDictionary, StringComparison.OrdinalIgnoreCase)
            )
            {
                entry = MlineStyleNameHere(to, name, definition);
                MlineStyles.Names[definition] = entry;
            }

            if (to.Contains(entry))
            {
                return to.GetAt(entry)?.Handle;
            }

            var unit = new Unit(null, definition, null);
            Collect(origin, definition, null, unit);

            if (TryHex(origin.OwnerOf(definition) ?? string.Empty, out ulong owner))
            {
                unit.Made[owner] = to.Handle;
            }

            var waiting = new List<string>();

            foreach (DxfItem item in unit.Order)
            {
                Rec record = origin.RecordAt(item, 0);
                List<Pair> pairs = PairsOf(record);
                int data = DataAt(record, pairs);

                for (int i = 1; i < data; i++)
                {
                    string pointer = IsPointer(pairs[i].Code) ? origin.Text(record, pairs[i]).Trim() : null;

                    if (pointer != null && BlockToCome(origin, pointer) && TryHex(pointer, out ulong block))
                    {
                        unit.Made[block] = DeferredMark + pointer;
                        TryHex(item.Handle, out ulong was);
                        waiting.Add(unit.Made[was]);
                    }
                }
            }

            TryHex(definition.Handle, out ulong key);
            string made = unit.Made[key];
            WriteUnits(
                origin,
                Copies ?? new InsertCopies(),
                new Dictionary<ulong, string>(),
                new List<Unit> { unit },
                out _
            );
            to.AddEntry(entry, made);
            _objects = null;

            if (
                entry != name
                && ObjectItem(made) is DxfItem renamed
                && DxfDBObject.OfObject(renamed) is DxfMlineStyle style
            )
            {
                style.Rename(entry);
                GeometryHelperLog.Info(
                    "DxfFile: the multiline style "
                        + name
                        + " differs from this drawing's and was brought as "
                        + entry
                        + "."
                );
            }

            foreach (string handle in waiting)
            {
                _deferred.Add(ObjectItem(handle));
            }

            return made;
        }

        // The entries of the extension dictionary of an entity that this copy leaves out: those another copy makes (its
        // annotation contexts; what stands for a dynamic block, CopyDynamicBlocks), and the association of a
        // dimension, which is a persistent reactor of the dimension and of every object it is tied to, not an object to copy.
        private static readonly string[] LeftOut =
        {
            DxfDimAssoc.Key,
            "AcDbContextDataManager",
            "AcDbBlockRepresentation",
        };

        /// <summary>
        /// Copies the extension dictionary of each entity of <paramref name="origin"/> that <c>DxfDatabase.WblockCloneObjects</c>
        /// copied (<paramref name="from"/>, whose copies are <paramref name="to"/>), as AutoCAD's deep clone copies the objects an
        /// entity owns: each entry with every object it owns, given a handle of its own here, every handle among them naming
        /// the copy of what it named (see <see cref="Mapped"/>), or its own where the copy is in the same drawing. The entries
        /// that another copy makes (annotation contexts, the representation of a dynamic block) are left to it, and so is
        /// the association of a dimension (<see cref="DxfDimAssoc.Key"/>), and the round trip of a table (ACAD_XREC_ROUNDTRIP, its
        /// content and geometry), which a table without an extension dictionary is given anew when it is saved: a clipped INSERT
        /// (ACAD_FILTER, a SPATIAL filter) comes out clipped. An object is copied only with the one that owns it:
        /// a pointer of 350 to 369 at an object owned by another (a GROUP, an object of the named object dictionary) is a pointer as
        /// 340 is: it names the copy where that was copied, else it is left as it is in the same drawing and null in another. Nothing in a
        /// drawing that holds no objects.
        /// <para>
        /// Fields come so too (ACAD_FIELD, of the entities and of their attributes), and the fields the cells of a table point
        /// at (344): each copy has fields of its own, listed in the drawing's list of fields, a field that reads an object
        /// reading its copy, or none in another drawing where it was left behind. A drawing older than R2004, which has no
        /// fields, takes the words alone.
        /// </para>
        /// </summary>
        internal void CopyExtensionEntries(
            DxfFile origin,
            IReadOnlyList<DxfItem> from,
            IReadOnlyList<DxfItem> to,
            InsertCopies copies
        )
        {
            if (!HoldsObjects || !UsesHandles())
            {
                return;
            }

            var units = new List<Unit>();
            List<KeyValuePair<DxfItem, DxfItem>> owners = WithAttributes(from, to);
            bool fields = Supports(1018);

            foreach (KeyValuePair<DxfItem, DxfItem> pair in owners)
            {
                DxfItem was = pair.Key;
                DxfItem now = pair.Value;
                string xdictionary = origin.Xdictionary(was);
                DxfItem root = xdictionary == null ? null : origin.ObjectItem(xdictionary);

                if (root == null || root.Type != "DICTIONARY")
                {
                    continue;
                }

                Rec dictionary = origin.RecordAt(root, 0);
                var entries = new List<string>();

                foreach (Pair group in PairsOf(dictionary))
                {
                    string name = group.Code == 3 ? origin.Text(dictionary, group).Trim() : null;

                    if (
                        name != null
                        && Array.IndexOf(LeftOut, name) < 0
                        && (fields || name != "ACAD_FIELD")
                        && !(was.Type == "ACAD_TABLE" && name == "ACAD_XREC_ROUNDTRIP")
                    )
                    {
                        entries.Add(name);
                    }
                }

                int before = units.Count;
                Plan(origin, xdictionary, now, entries.ToArray(), units);

                // The extension dictionary names its owner (330), which is the entity copied.
                if (units.Count > before && TryHex(was.Handle ?? string.Empty, out ulong handle))
                {
                    units[units.Count - 1].Made[handle] = now.Handle;
                }
            }

            List<(DxfTable Copy, DxfTable Original, List<(int Row, int Column, string Handle)> Cells)> tables =
                PlanCellFields(origin, from, to, units);

            if (units.Count > 0)
            {
                if (copies == null)
                {
                    copies = new InsertCopies();

                    foreach (KeyValuePair<DxfItem, DxfItem> pair in owners)
                    {
                        copies.Entity(pair.Key, pair.Value);
                    }
                }

                WriteUnits(origin, copies, new Dictionary<ulong, string>(), units, out _);
            }

            foreach ((DxfTable copy, DxfTable original, List<(int, int, string)> cells) in tables)
            {
                copy.PointFields(cells, original);
            }

            CopyDataLinks(origin, from, to);
        }

        // Links the ranges of each copied table as its original's are, as AutoCAD 2021 keeps the data links of a table it
        // clones: to the same DATALINK within a drawing, and in another to the one of its name there, or a copy of it in
        // ACAD_DATALINK. A drawing older than R2007, whose tables keep no links, takes the words alone.
        private void CopyDataLinks(DxfFile origin, IReadOnlyList<DxfItem> from, IReadOnlyList<DxfItem> to)
        {
            if (!Supports(1021))
            {
                return;
            }

            for (int i = 0; i < from.Count; i++)
            {
                if (
                    from[i].Type != "ACAD_TABLE"
                    || to[i].Type != "ACAD_TABLE"
                    || origin.Xdictionary(from[i]) == null
                    || !(DxfEntity.Of(from[i]) is DxfTable was)
                    || !(DxfEntity.Of(to[i]) is DxfTable now)
                )
                {
                    continue;
                }

                foreach ((DxfCellRange range, DxfDataLink link) in was.LinkedRanges())
                {
                    DxfDataLink here = link;

                    if (!ReferenceEquals(origin, this))
                    {
                        string name = link.Name;
                        string made = name == null ? null : BringDefinition(origin, "ACAD_DATALINK", name, link.Item);
                        here = made == null ? null : DxfDBObject.OfObject(ObjectItem(made)) as DxfDataLink;
                    }

                    var cells = new DxfCellRange(range.TopRow, range.LeftColumn, range.BottomRow, range.RightColumn);

                    if (here != null && now.GetDataLink(cells).Count == 0)
                    {
                        now.SetDataLink(cells, here);
                    }
                }
            }
        }

        // The entities copied with their copies, the attributes of an INSERT after it with theirs.
        private static List<KeyValuePair<DxfItem, DxfItem>> WithAttributes(
            IReadOnlyList<DxfItem> from,
            IReadOnlyList<DxfItem> to
        )
        {
            var pairs = new List<KeyValuePair<DxfItem, DxfItem>>(from.Count);

            for (int i = 0; i < from.Count; i++)
            {
                pairs.Add(new KeyValuePair<DxfItem, DxfItem>(from[i], to[i]));

                if (
                    from[i].Type == "INSERT"
                    && DxfEntity.Of(from[i]) is DxfBlockReference was
                    && DxfEntity.Of(to[i]) is DxfBlockReference now
                )
                {
                    pairs.AddRange(
                        was.AttributeCollection.Zip(now.AttributeCollection, (a, b) =>
                            new KeyValuePair<DxfItem, DxfItem>(a.Item, b.Item)
                        )
                    );
                }
            }

            return pairs;
        }

        // Plans a copy of each field the cells of the tables copied point at (344), as AutoCAD's deep clone takes the fields a
        // table holds; gives for each copied table what its cells are to point at once the fields are written. A field that
        // comes with something else copied (the text of the table's block that holds it) is that one.
        private List<(
            DxfTable Copy,
            DxfTable Original,
            List<(int Row, int Column, string Handle)> Cells
        )> PlanCellFields(DxfFile origin, IReadOnlyList<DxfItem> from, IReadOnlyList<DxfItem> to, List<Unit> units)
        {
            var tables = new List<(DxfTable, DxfTable, List<(int, int, string)>)>();
            Dictionary<ulong, string> planned = null;

            for (int i = 0; i < from.Count; i++)
            {
                if (
                    from[i].Type != "ACAD_TABLE"
                    || to[i].Type != "ACAD_TABLE"
                    || !(DxfEntity.Of(from[i]) is DxfTable was)
                    || !(DxfEntity.Of(to[i]) is DxfTable now)
                )
                {
                    continue;
                }

                List<(int Row, int Column, string Handle)> cells = was.FieldPointers();

                if (cells.Count == 0)
                {
                    continue;
                }

                if (planned == null)
                {
                    planned = new Dictionary<ulong, string>();

                    foreach (KeyValuePair<ulong, string> made in units.SelectMany(u => u.Made))
                    {
                        planned[made.Key] = made.Value;
                    }
                }

                PlanFields(origin, cells, to[i], planned, units);
                tables.Add((now, was, cells));
            }

            return tables;
        }

        // Plans a copy of the field each cell points at, for the table given, and puts in the cell's place the handle of the
        // copy, or null where it points at no field, or this drawing has none; planned holds what is copied already.
        private void PlanFields(
            DxfFile origin,
            List<(int Row, int Column, string Handle)> cells,
            DxfItem table,
            Dictionary<ulong, string> planned,
            List<Unit> units
        )
        {
            for (int k = 0; k < cells.Count; k++)
            {
                string handle = cells[k].Handle;
                string copy = null;

                if (TryHex(handle, out ulong key) && !planned.TryGetValue(key, out copy))
                {
                    if (Supports(1018) && origin.ObjectItem(handle) is DxfItem field && field.Type == "FIELD")
                    {
                        var unit = new Unit(null, field, null);
                        Collect(origin, field, null, unit);

                        // The field's owner there, the table or a text of its block, is the copy of the table here.
                        if (TryHex(origin.OwnerOf(field) ?? string.Empty, out ulong owner) && owner != 0)
                        {
                            unit.Made[owner] = table.Handle;
                        }

                        units.Add(unit);

                        foreach (KeyValuePair<ulong, string> made in unit.Made)
                        {
                            planned[made.Key] = made.Value;
                        }

                        copy = unit.Made[key];
                    }
                }

                // A pointer at no field of the drawing, or into a drawing that has none, is taken out.
                cells[k] = (cells[k].Row, cells[k].Column, copy);
            }
        }

        /// <summary>
        /// Gives a copy of a table appended by itself (<c>DxfEntity.Clone</c>) fields of its own, copies of those its cells
        /// named in the drawing of the table copied from, as <see cref="CopyExtensionEntries"/> copies them. A cell whose field
        /// is gone from there, or that goes into a drawing of no fields, keeps its words and names none.
        /// </summary>
        internal void CopyClonedFields(
            DxfFile origin,
            DxfTable original,
            DxfTable copy,
            List<(int Row, int Column, string Handle)> cells
        )
        {
            if (!HoldsObjects || !UsesHandles())
            {
                return;
            }

            var units = new List<Unit>();
            PlanFields(origin, cells, copy.Item, new Dictionary<ulong, string>(), units);

            if (units.Count > 0)
            {
                var copies = new InsertCopies();
                copies.Entity(original.Item, copy.Item);
                WriteUnits(origin, copies, new Dictionary<ulong, string>(), units, out _);
            }

            copy.PointFields(cells, original);
        }

        /// <summary>
        /// Plans the copy of an extension dictionary of the other drawing (its handle, null for none) for an owner here: the
        /// dictionary with the entries of the names given, and every object they own, each given a handle here; nothing where
        /// it has none of them.
        /// </summary>
        private void Plan(DxfFile origin, string xdictionary, DxfItem owner, string[] entries, List<Unit> units)
        {
            DxfItem root = origin.ObjectItem(xdictionary);

            if (
                root == null
                || root.Type != "DICTIONARY"
                || !Array.Exists(entries, e => origin.Entry(origin.RecordAt(root, 0), e) != null)
            )
            {
                return;
            }

            DxfItem existing = ObjectItem(Xdictionary(owner));

            if (existing != null && existing.Type != "DICTIONARY")
            {
                existing = null;
            }

            var unit = new Unit(owner, root, entries, existing);
            Collect(origin, root, entries, unit);
            units.Add(unit);
        }

        /// <summary>
        /// Adds an object of the other drawing to those to copy for an owner here, given a handle here, and then each object it
        /// owns (a pointer of 350 to 369, as AutoCAD's deep clone follows them, its extension dictionary among them, at an object whose
        /// owner, its 330, is the object that points at it; a pointer at any other object is taken as 340 is, see <see cref="Mapped"/>),
        /// depth first in the order of its groups; of a dictionary whose entries are chosen (<paramref name="kept"/>), only those. An
        /// object met again is copied once.
        /// </summary>
        private void Collect(DxfFile origin, DxfItem item, string[] kept, Unit unit)
        {
            // One object within another, however deep, as a field holds fields, without going as deep on the stack.
            var open = new Stack<IEnumerator<DxfItem>>();
            open.Push(Owned(origin, item, kept, unit).GetEnumerator());

            while (open.Count > 0)
            {
                IEnumerator<DxfItem> at = open.Peek();

                if (at.MoveNext())
                {
                    open.Push(Owned(origin, at.Current, null, unit).GetEnumerator());
                }
                else
                {
                    open.Pop().Dispose();
                }
            }
        }

        // Collect at one object: it is noted, and each object it owns given in turn.
        private IEnumerable<DxfItem> Owned(DxfFile origin, DxfItem item, string[] kept, Unit unit)
        {
            if (!TryHex(item.Handle ?? string.Empty, out ulong handle) || handle == 0 || unit.Made.ContainsKey(handle))
            {
                yield break;
            }

            if (item == unit.Root && unit.Existing != null)
            {
                unit.Made.Add(handle, unit.Existing.Handle);
            }
            else
            {
                unit.Made.Add(handle, NewHandle());
                unit.Order.Add(item);
            }

            Rec record = origin.RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            bool skipped = false;

            for (int i = 1; i < data; i++)
            {
                int code = pairs[i].Code;

                if (kept != null && code == 3)
                {
                    skipped = Array.IndexOf(kept, origin.Text(record, pairs[i]).Trim()) < 0;
                }
                else if (
                    (code >= 350 && code <= 369)
                    && !skipped
                    && origin.ObjectItem(origin.Text(record, pairs[i])) is DxfItem owned
                    && IsOwnedBy(origin, owned, handle)
                )
                {
                    yield return owned;
                }
            }
        }

        /// <summary>Whether the owner of an object of the other drawing (its 330) is the object of the handle given.</summary>
        private static bool IsOwnedBy(DxfFile origin, DxfItem owned, ulong handle) =>
            TryHex(origin.OwnerOf(owned) ?? string.Empty, out ulong owner) && owner == handle;

        /// <summary>
        /// The record of an object of the other drawing as it is copied here: its groups as they are but its handle, that of its
        /// copy; each pointer (320 to 369, 390 to 399, 480, 481) and handle of data (1005) the copy of what it names, as
        /// <see cref="Mapped"/> gives it, a reactor naming nothing left out; of a dictionary whose entries are chosen
        /// (<paramref name="kept"/>), only those. The applications of its extended data are added to those to register.
        /// </summary>
        private Rec CopiedObject(
            DxfFile origin,
            DxfItem item,
            string[] kept,
            Dictionary<ulong, string> own,
            Dictionary<ulong, string> first,
            Dictionary<ulong, string> records,
            InsertCopies copies,
            List<string> applications,
            ref int nulled
        )
        {
            Rec record = origin.RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);
            var b = new Builder(this);
            b.Group(0, record.Type);
            bool reactors = false;
            List<string> reactorHandles = null;
            bool skipped = false;

            for (int i = 1; i < pairs.Count; i++)
            {
                int code = pairs[i].Code;
                string text = origin.Text(record, pairs[i]);

                if (code == 999)
                {
                    continue;
                }

                if (i < data && code == 5)
                {
                    TryHex(text.Trim(), out ulong handle);

                    // A second handle, which a damaged record can hold, names no object copied: it is left out.
                    if (own.TryGetValue(handle, out string given))
                    {
                        b.Group(5, given);
                    }

                    continue;
                }

                if (i < data && code == 102)
                {
                    string tag = text.Trim();

                    if (tag == "{ACAD_REACTORS")
                    {
                        reactors = true;
                        reactorHandles = new List<string>();
                        continue;
                    }

                    if (reactors && tag == "}")
                    {
                        if (reactorHandles != null && reactorHandles.Count > 0)
                        {
                            b.Group(102, "{ACAD_REACTORS");

                            foreach (string keptReactor in reactorHandles)
                            {
                                b.Group(330, keptReactor);
                            }

                            b.Group(102, "}");
                        }

                        reactors = false;
                        reactorHandles = null;
                        continue;
                    }

                    reactors = false;
                    reactorHandles = null;
                }
                else if (i < data && kept != null && code == 3)
                {
                    skipped = Array.IndexOf(kept, text.Trim()) < 0;
                }

                if (skipped && i < data && (code == 3 || code == 350 || code == 360))
                {
                    continue;
                }

                // An entry of a dictionary whose object is not copied, as one a DWG holds of a class the library does not read, is
                // left out with its name: a name pointing at null (0) is an error to AutoCAD 2021's AUDIT.
                if (
                    i + 1 < data
                    && code == 3
                    && (pairs[i + 1].Code == 350 || pairs[i + 1].Code == 360)
                    && record.Type.EndsWith("DICTIONARY", StringComparison.Ordinal)
                    && Mapped(origin.Text(record, pairs[i + 1]), own, first, records, origin, copies) == "0"
                )
                {
                    i++;
                    continue;
                }

                if (i >= data && code == 1001)
                {
                    string application = text.Trim();

                    if (!applications.Exists(a => string.Equals(a, application, StringComparison.OrdinalIgnoreCase)))
                    {
                        applications.Add(application);
                    }
                }

                if ((i < data && IsPointer(code)) || code == 1005)
                {
                    string now = Mapped(text, own, first, records, origin, copies);

                    if (now == "0" && text.Trim() != "0")
                    {
                        if (reactors && code == 330)
                        {
                            continue;
                        }

                        nulled++;
                    }
                    else if (reactors && code == 330)
                    {
                        reactorHandles.Add(now);
                        continue;
                    }

                    b.Group(code, now);
                    continue;
                }

                b.Group(code, text);
            }

            return b.Done(record.Type);
        }

        /// <summary>
        /// The handle here a handle of the other drawing is taken to: the copy of an object copied for the same owner, else its
        /// first copy; of an entity copied; of a block record (the block copied, or this drawing's own of the name); else of a
        /// record of a table or an object of the named object dictionary of the same name; null (0) where there is none.
        /// </summary>
        private string Mapped(
            string pointer,
            Dictionary<ulong, string> own,
            Dictionary<ulong, string> first,
            Dictionary<ulong, string> records,
            DxfFile origin,
            InsertCopies copies
        )
        {
            if (!TryHex(pointer.Trim(), out ulong handle) || handle == 0)
            {
                return pointer.Trim();
            }

            if (
                own.TryGetValue(handle, out string copy)
                || first.TryGetValue(handle, out copy)
                || copies.Entities.TryGetValue(handle, out copy)
                || records.TryGetValue(handle, out copy)
            )
            {
                return copy;
            }

            return ReferenceEquals(origin, this) ? pointer.Trim() : Equivalent(origin, pointer) ?? "0";
        }

        /// <summary>Adds the record of an object copied at the end of the OBJECTS section, under its handle, as <see cref="AddObject"/> adds one.</summary>
        private void AddCopiedObject(Rec record, string handle)
        {
            var piece = new Piece(new List<Rec> { record });
            var item = new DxfItem(this, piece, record.Type) { Home = PutBefore(ObjectsEnd(), piece) };
            TryHex(handle, out ulong key);
            ObjectIndex()[key] = item;
            Edited();
        }

        /// <summary>The handle of the extension dictionary of a record (<c>{ACAD_XDICTIONARY</c>); null where it has none.</summary>
        private string Xdictionary(DxfItem item)
        {
            Rec record = RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            int data = DataAt(record, pairs);

            for (int i = 1; i < data; i++)
            {
                if (pairs[i].Code == 102 && Text(record, pairs[i]).Trim() == "{ACAD_XDICTIONARY")
                {
                    int next = i + 1;

                    while (next < data && pairs[next].Code == 999)
                    {
                        next++;
                    }

                    if (next < data && pairs[next].Code == 360)
                    {
                        return Text(record, pairs[next]).Trim();
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// The handle of the dynamic block a block record or an INSERT stands for: the 1005 of its extended data
        /// AcDbBlockRepBTag, else the 340 of the AcDbRepData of the dictionary AcDbBlockRepresentation of its extension
        /// dictionary; null where it stands for none.
        /// </summary>
        private string Represented(DxfItem item)
        {
            Rec record = RecordAt(item, 0);
            List<Pair> pairs = PairsOf(record);
            bool tag = false;

            for (int i = DataAt(record, pairs); i < pairs.Count; i++)
            {
                if (pairs[i].Code == 1001)
                {
                    tag = string.Equals(
                        Text(record, pairs[i]).Trim(),
                        "AcDbBlockRepBTag",
                        StringComparison.OrdinalIgnoreCase
                    );
                }
                else if (tag && pairs[i].Code == 1005)
                {
                    return Text(record, pairs[i]).Trim();
                }
            }

            DxfItem dictionary = ObjectItem(Xdictionary(item));
            DxfItem representation =
                dictionary == null ? null : ObjectItem(Entry(RecordAt(dictionary, 0), "AcDbBlockRepresentation"));
            DxfItem data =
                representation == null ? null : ObjectItem(Entry(RecordAt(representation, 0), "AcDbRepData"));
            return data == null ? null : ValueOf(data, 340)?.Trim();
        }

        /// <summary>Lists in another file's CLASSES section the class of a DXF name this file lists, as this file lists it: its C++ name, application and proxy flags; nothing where this file lists none.</summary>
        private void CopyClass(DxfFile target, string dxfName)
        {
            foreach (Section section in _sections)
            {
                if (section.Name != "CLASSES")
                {
                    continue;
                }

                foreach (Rec record in Inside(section))
                {
                    DxfReader.Record read = Record(record);

                    if (
                        record.Type == "CLASS"
                        && string.Equals(
                            (read.Text(1) ?? string.Empty).Trim(),
                            dxfName,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        int flags = int.TryParse(
                            read.Text(90)?.Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int value
                        )
                            ? value
                            : 0;
                        target.AddClass(
                            dxfName,
                            (read.Text(2) ?? string.Empty).Trim(),
                            flags,
                            (read.Text(3) ?? "ObjectDBX Classes").Trim()
                        );
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Merges the kept entries of <paramref name="sourceRoot"/> (with handles remapped through <paramref name="own"/> and
        /// <paramref name="first"/>) into an existing extension <c>DICTIONARY</c>, preserving all other entries already there.
        /// </summary>
        private void MergeDictionary(
            DxfFile origin,
            DxfItem sourceRoot,
            string[] kept,
            DxfItem existing,
            Dictionary<ulong, string> own,
            Dictionary<ulong, string> first
        )
        {
            var added = new List<KeyValuePair<string, KeyValuePair<int, string>>>();
            Rec srcRec = origin.RecordAt(sourceRoot, 0);
            List<Pair> srcPairs = PairsOf(srcRec);
            int srcData = DataAt(srcRec, srcPairs);
            string pendingName = null;

            for (int i = 1; i < srcData; i++)
            {
                int code = srcPairs[i].Code;

                if (code == 999)
                {
                    continue;
                }

                if (code == 3)
                {
                    string name = origin.Text(srcRec, srcPairs[i]).Trim();
                    pendingName = Array.IndexOf(kept, name) >= 0 ? name : null;
                }
                else if ((code == 350 || code == 360) && pendingName != null)
                {
                    string target = origin.Text(srcRec, srcPairs[i]).Trim();

                    if (
                        TryHex(target, out ulong key)
                        && (own.TryGetValue(key, out string mapped) || first.TryGetValue(key, out mapped))
                    )
                    {
                        added.Add(
                            new KeyValuePair<string, KeyValuePair<int, string>>(
                                pendingName,
                                new KeyValuePair<int, string>(code, mapped)
                            )
                        );
                    }

                    pendingName = null;
                }
            }

            if (added.Count == 0)
            {
                return;
            }

            var incoming = new HashSet<string>(added.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
            List<DxfTypedValue> tail = TailOf(existing, 0);
            var merged = new List<KeyValuePair<int, string>>(tail.Count + added.Count * 2);

            for (int i = 0; i < tail.Count; i++)
            {
                if (
                    tail[i].TypeCode == 3
                    && incoming.Contains((tail[i].Value ?? string.Empty).Trim())
                    && i + 1 < tail.Count
                    && (tail[i + 1].TypeCode == 350 || tail[i + 1].TypeCode == 360)
                )
                {
                    i++;
                    continue;
                }

                merged.Add(new KeyValuePair<int, string>(tail[i].TypeCode, tail[i].Value));
            }

            foreach (KeyValuePair<string, KeyValuePair<int, string>> entry in added)
            {
                merged.Add(new KeyValuePair<int, string>(3, entry.Key));
                merged.Add(entry.Value);
            }

            ReplaceTail(existing, 0, merged);
        }

        /// <summary>The objects of the other drawing to copy for one owner here: the owner, the extension dictionary copied for it and the entries kept of it, the objects in the order they are written, and the handle of each one's copy.</summary>
        private sealed class Unit
        {
            internal Unit(DxfItem owner, DxfItem root, string[] kept, DxfItem existing = null)
            {
                Owner = owner;
                Root = root;
                Kept = kept;
                Existing = existing;
            }

            internal DxfItem Owner { get; }

            internal DxfItem Root { get; }

            internal string[] Kept { get; }

            internal DxfItem Existing { get; }

            internal List<DxfItem> Order { get; } = new List<DxfItem>();

            internal Dictionary<ulong, string> Made { get; } = new Dictionary<ulong, string>();
        }

        /// <summary>The entities and blocks <c>DxfDatabase.Insert</c> or <c>WblockCloneObjects</c> copied from another drawing into this one, while it lasts.</summary>
        internal sealed class InsertCopies
        {
            private readonly Dictionary<ulong, string> _entities = new Dictionary<ulong, string>();

            // The entities copied together and their copies, whose handles are read only where a dynamic block is copied: reading
            // the handle of each of 10 000 splines cost a twentieth of their insert.
            private readonly List<KeyValuePair<DxfItem, DxfItem>> _pending = new List<KeyValuePair<DxfItem, DxfItem>>();

            /// <summary>The handle there of each entity copied, with the handle of its copy here.</summary>
            internal Dictionary<ulong, string> Entities
            {
                get
                {
                    foreach (KeyValuePair<DxfItem, DxfItem> pair in _pending)
                    {
                        Entity(pair.Key.Handle, pair.Value.Handle);
                    }

                    _pending.Clear();
                    return _entities;
                }
            }

            /// <summary>
            /// The name there of each block copied, letters of either case the same, with the names of its copies here in the
            /// order they were made: an anonymous block placed by two INSERTs is copied once for the call, as AutoCAD keeps one.
            /// </summary>
            internal Dictionary<string, List<string>> Blocks { get; } =
                new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            /// <summary>
            /// Whether an INSERT copied brings the dynamic block its anonymous block stands for, as <c>WblockCloneObjects</c>
            /// copies into a drawing that keeps dynamic blocks; <c>DxfDatabase.Insert</c> merges every named block it needs.
            /// </summary>
            internal bool BringsDynamicBlocks { get; set; }

            /// <summary>
            /// The names there of the dynamic blocks the INSERTs copied place, itself or by an anonymous block standing for it, as
            /// found while <see cref="BringsDynamicBlocks"/> lasts, each once.
            /// </summary>
            internal List<string> Dynamic { get; } = new List<string>();

            /// <summary>Notes the copy of an entity, by the two handles.</summary>
            internal void Entity(string was, string copy)
            {
                if (was != null && copy != null && TryHex(was.Trim(), out ulong handle) && handle != 0)
                {
                    _entities[handle] = copy;
                }
            }

            /// <summary>Notes the copy of an entity, by the two items, their handles read when <see cref="Entities"/> is first asked for.</summary>
            internal void Entity(DxfItem was, DxfItem copy) =>
                _pending.Add(new KeyValuePair<DxfItem, DxfItem>(was, copy));

            /// <summary>Notes a copy of a block, by its name there and the name of the copy.</summary>
            internal void Block(string was, string copy)
            {
                if (!Blocks.TryGetValue(was, out List<string> names))
                {
                    names = new List<string>();
                    Blocks.Add(was, names);
                }

                names.Add(copy);
            }
        }

        #endregion
    }
}
