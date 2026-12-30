using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // Bringing erased entities back, as AutoCAD's OOPS does.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Brings entities of this drawing that were erased back, as AutoCAD's OOPS does: each with its own handle, owner and
        /// records, so that what pointed at the handle points at the entity again, in its block where it stood.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What <see cref="DxfEntity.Erase"/> took away when the file was saved or its text asked for comes back too: the entity
        /// is listed again by the GROUPs that listed it (at its place among their members), by the lists of reactors that
        /// held it, by the SORTENTSTABLE and the dictionaries that named it, and the objects that went with it, such as its
        /// extension dictionary and a dimension's DIMASSOC, are written again with their handles. The handles of its records,
        /// a POLYLINE's vertices and end and an INSERT's attributes among them, are given back, and <c>$HANDSEED</c> stays as
        /// it was. A LINE 100 long with the handle 2F in a GROUP of two lines, erased, the drawing saved and then brought back,
        /// is the LINE 2F again in that GROUP. A pointer of the entity's own at something that was erased or purged since (a
        /// GROUP deleted, an entity erased) is not written again, and one that was taken out of a record that is erased itself
        /// is put back when that record comes back.
        /// </para>
        /// <para>
        /// It stands where it stood, as AutoCAD keeps an erased entity in its place: LINEs 1, 2 and 3 of a drawing, 1 erased
        /// and brought back, are 1, 2 and 3 again in the order of the block (probed with <c>entnext</c> in accoreconsole).
        /// That holds whatever was erased, saved or read in between, and in whatever order the entities come back: 1 erased, the
        /// drawing saved, 2 erased, then 1 brought back and after it 2, are 1, 2 and 3.
        /// </para>
        /// <para>
        /// The entity objects are the same objects: the <see cref="DxfEntity"/> that was erased reads as the entity from then
        /// on, and is not erased. Only what <see cref="DxfEntity.Erase"/> does for every entity is undone: the other columns
        /// of an MTEXT that was erased with them, and the overrides a viewport's layers kept, are not, so a viewport is refused.
        /// Entities erased by one call come back by one call, which reads the file once: bringing back 10 000 of them one at a
        /// time would read it 10 000 times. What is kept to put entities back grows with those erased until
        /// <see cref="ForgetUnerase"/> lets it go.
        /// </para>
        /// </remarks>
        /// <param name="entities">The entities, each once, erased from this drawing and not since moved to another block.</param>
        /// <exception cref="ArgumentNullException">Thrown when the entities are null.</exception>
        /// <exception cref="ArgumentException">Thrown when an entity is null, given twice, not erased, of another drawing, or
        /// <see cref="UneraseRefusal(DxfEntity)"/> names a reason; nothing is brought back then.</exception>
        public void UneraseObjects(IEnumerable<DxfEntity> entities)
        {
            if (entities == null)
            {
                throw new ArgumentNullException(nameof(entities));
            }

            var list = new List<DxfEntity>();
            var items = new List<DxfItem>();
            var seen = new HashSet<DxfItem>();

            foreach (DxfEntity entity in entities)
            {
                if (entity == null)
                {
                    throw new ArgumentException("An entity to bring back is null.", nameof(entities));
                }

                string refusal = UneraseRefusal(entity);

                if (refusal != null)
                {
                    throw new ArgumentException(refusal, nameof(entities));
                }

                if (!seen.Add(entity.Item))
                {
                    throw new ArgumentException(
                        "The " + entity.Item.Type + " " + (entity.Handle ?? string.Empty) + " is given twice.",
                        nameof(entities)
                    );
                }

                list.Add(entity);
                items.Add(entity.Item);
            }

            if (list.Count == 0)
            {
                return;
            }

            DxfItem[] back = File.Unerase(items);

            for (int i = 0; i < list.Count; i++)
            {
                list[i].Bind(back[i]);
            }

            File.TieAgain(list);
        }

        /// <summary>
        /// Says why <see cref="UneraseObjects(IEnumerable{DxfEntity})"/> would refuse an entity, so that a caller can bring it back some other way
        /// before it asks: it is not erased (or went by another way than <see cref="DxfEntity.Erase"/>), is of another drawing,
        /// belongs to the entity it follows, is a viewport, is of a block that was erased, or names a layer, linetype, text
        /// style, dimension style or block that was purged since it was erased, as an INSERT of a block purged or a LINE on a layer
        /// purged.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The reason, in a sentence; null where it can be brought back.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the entity is null.</exception>
        public string UneraseRefusal(DxfEntity entity)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            DxfItem item = entity.Item;

            if (item == null || item.File != File || item.Parent != null)
            {
                return "The "
                    + entity.GetType().Name
                    + " is not an entity of this drawing, or belongs to the entity it follows.";
            }

            string name = "The " + item.Type + " " + (item.Handle ?? string.Empty);

            if (!entity.IsErased || item.Space == null || !File.CanUnerase(item))
            {
                return name + " is not erased, or went by another way than Erase.";
            }

            if (entity is DxfViewport)
            {
                return name + " is a viewport: its layers' overrides are not brought back with it.";
            }

            if (item.Space.Record != null && item.Space.Record.Gone)
            {
                return name + " is of a block that was erased.";
            }

            string gone = null;

            if (!string.IsNullOrEmpty(entity.Layer) && !LayerTable.Has(entity.Layer))
            {
                gone = "the layer " + entity.Layer;
            }
            else if (
                !string.IsNullOrEmpty(entity.Linetype)
                && !string.Equals(entity.Linetype, "BYLAYER", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entity.Linetype, "BYBLOCK", StringComparison.OrdinalIgnoreCase)
                && !LinetypeTable.Has(entity.Linetype)
            )
            {
                gone = "the linetype " + entity.Linetype;
            }
            else if (
                entity is DxfBlockReference reference
                && !string.IsNullOrEmpty(reference.Name)
                && !BlockTable.Has(reference.Name)
            )
            {
                gone = "the block " + reference.Name;
            }

            string textStyle = (entity as DxfDBText)?.TextStyleName ?? (entity as DxfMText)?.TextStyleName;
            string dimStyle = (entity as DxfDimension)?.DimensionStyleName
                ?? (entity as DxfLeader)?.DimensionStyleName
                ?? (entity as DxfTolerance)?.DimensionStyleName;

            if (gone == null && !string.IsNullOrEmpty(textStyle) && !TextStyleTable.Has(textStyle))
            {
                gone = "the text style " + textStyle;
            }
            else if (gone == null && !string.IsNullOrEmpty(dimStyle) && !DimStyleTable.Has(dimStyle))
            {
                gone = "the dimension style " + dimStyle;
            }

            if (gone == null && entity is DxfTable table && !string.IsNullOrEmpty(table.TableStyleName))
            {
                gone =
                    TableStyleDictionary != null && !TableStyleDictionary.Contains(table.TableStyleName)
                        ? "the table style " + table.TableStyleName
                        : null;
            }

            if (gone == null && entity is DxfMLeader leader && !string.IsNullOrEmpty(leader.MLeaderStyle))
            {
                gone =
                    MLeaderStyleDictionary != null && !MLeaderStyleDictionary.Contains(leader.MLeaderStyle)
                        ? "the multileader style " + leader.MLeaderStyle
                        : null;
            }

            if (gone == null && entity is DxfBlockReference attributed)
            {
                foreach (
                    DxfAttributeReference attribute in attributed.AttributeCollection.OfType<DxfAttributeReference>()
                )
                {
                    if (!string.IsNullOrEmpty(attribute.TextStyleName) && !TextStyleTable.Has(attribute.TextStyleName))
                    {
                        gone = "the text style " + attribute.TextStyleName;
                        break;
                    }
                }
            }

            return gone == null ? null : name + " names " + gone + ", which was purged since it was erased.";
        }

        /// <summary>
        /// Brings erased objects of this drawing back: entities as <see cref="UneraseObjects(IEnumerable{DxfEntity})"/> does,
        /// and XRECORDs and dictionaries as AutoCAD 2021's <c>Erase(false)</c> brings one back within the transaction that
        /// erased it: each with its handle, its data and its entry, under its name in the dictionary it was erased from.
        /// </summary>
        /// <remarks>
        /// <para>
        /// An XRECORD <c>K</c> of the named objects dictionary, erased and brought back, is <c>K</c> again with the handle it
        /// had. A dictionary comes back empty, as AutoCAD 2021 gives it back: the objects erased with it stay erased, and are
        /// not brought back; an object erased from it before, by itself, can still be.
        /// </para>
        /// <para>
        /// AutoCAD 2021 also brings an object back once the transaction that erased it is committed, and one whose name was
        /// taken since, but leaves it in no dictionary then, so that it is not saved: the library refuses a name taken, and a
        /// caller that wants an object in no dictionary takes its entry out again. An object erased some other way than from
        /// its dictionary (<see cref="DxfDBObject.Erase"/>, <see cref="DxfDBDictionary.Remove(string)"/>), a symbol table
        /// record and every other kind of object are refused.
        /// </para>
        /// </remarks>
        /// <param name="objects">The objects, each once; a dictionary before what was erased from it.</param>
        /// <exception cref="ArgumentNullException">Thrown when the objects are null.</exception>
        /// <exception cref="ArgumentException">Thrown when an object is null, given twice, or <see cref="UneraseRefusal(DxfDBObject)"/>
        /// names a reason; nothing is brought back then.</exception>
        public void UneraseObjects(IEnumerable<DxfDBObject> objects)
        {
            if (objects == null)
            {
                throw new ArgumentNullException(nameof(objects));
            }

            var entities = new List<DxfEntity>();
            var others = new List<DxfDBObject>();
            var seen = new HashSet<DxfItem>();
            var dictionaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfDBObject value in objects)
            {
                if (value == null)
                {
                    throw new ArgumentException("An object to bring back is null.", nameof(objects));
                }

                string refusal = value is DxfEntity entity
                    ? UneraseRefusal(entity)
                    : ObjectRefusal(value, dictionaries);

                if (refusal != null)
                {
                    throw new ArgumentException(refusal, nameof(objects));
                }

                if (!seen.Add(value.Item))
                {
                    throw new ArgumentException(
                        "The " + value.Item.Type + " " + (value.Handle ?? string.Empty) + " is given twice.",
                        nameof(objects)
                    );
                }

                if (value is DxfEntity back)
                {
                    entities.Add(back);
                    continue;
                }

                File.TryErasedEntry(value.Item, out KeyValuePair<string, string> entry);

                if (!names.Add(entry.Key + "\n" + entry.Value))
                {
                    throw new ArgumentException(
                        "Two of the objects were erased from the entry " + entry.Value + " of one dictionary.",
                        nameof(objects)
                    );
                }

                if (value is DxfDBDictionary)
                {
                    dictionaries.Add(value.Handle);
                }

                others.Add(value);
            }

            UneraseObjects(entities);

            foreach (DxfDBObject value in others)
            {
                File.TryErasedEntry(value.Item, out KeyValuePair<string, string> entry);
                value.Bind(File.UneraseObject(value.Item));
                var owner = (DxfDBDictionary)DxfDBObject.OfObject(File.ObjectItem(entry.Key));
                owner.AddEntry(entry.Value, value.Handle);
                (value as DxfDBDictionary)?.DropErased();
            }
        }

        /// <summary>
        /// Says why <see cref="UneraseObjects(IEnumerable{DxfDBObject})"/> would refuse an object: it is an entity
        /// <see cref="UneraseRefusal(DxfEntity)"/> refuses; it is not an XRECORD or a dictionary of this drawing erased from its
        /// dictionary by itself; that dictionary is erased; its name was taken since; or its extension dictionary was left out
        /// by a save and cannot be written again. An extension dictionary of dictionaries and XRECORDs alone is written again
        /// with the object, after any number of saves, unless <see cref="ForgetUnerase"/> let go of it; one that holds any
        /// other object is not.
        /// </summary>
        /// <param name="value">The object.</param>
        /// <returns>The reason, in a sentence; null where it can be brought back.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the object is null.</exception>
        public string UneraseRefusal(DxfDBObject value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return value is DxfEntity entity ? UneraseRefusal(entity) : ObjectRefusal(value, null);
        }

        // The refusal of an object that is no entity; the dictionaries given are those coming back before it.
        private string ObjectRefusal(DxfDBObject value, HashSet<string> coming)
        {
            DxfItem item = value.Item;

            if (!(value is DxfXrecord) && !(value is DxfDBDictionary))
            {
                return "The " + value.GetType().Name + " is not brought back: entities, XRECORDs and dictionaries are.";
            }

            if (item == null || item.File != File)
            {
                return "The " + value.GetType().Name + " is not an object of this drawing.";
            }

            string name = "The " + item.Type + " " + (value.Handle ?? string.Empty);

            if (!File.TryErasedEntry(item, out KeyValuePair<string, string> entry))
            {
                return name + " is not erased, or was not erased from its dictionary by itself.";
            }

            DxfItem owner = File.ObjectItem(entry.Key);

            if (owner == null)
            {
                return coming != null && coming.Contains(entry.Key)
                    ? null
                    : name + " was erased from a dictionary that is erased.";
            }

            if (((DxfDBDictionary)DxfDBObject.OfObject(owner)).Contains(entry.Value))
            {
                return name
                    + " stood under the name "
                    + entry.Value
                    + ", which was taken since: AutoCAD 2021 leaves such an object in no dictionary, and saves it not.";
            }

            string extension = File.ExtensionDictionaryOf(item);
            return extension != null && File.ObjectItem(extension) == null && !File.CanPutBackExtension(item, extension)
                ? name
                    + " had an extension dictionary, which was left out of the drawing since it was erased and is not kept, "
                    + "or holds more than dictionaries and XRECORDs."
                : null;
        }

        /// <summary>
        /// Lets go of what is kept to bring erased entities back with their groups, reactors and objects, but for the entities
        /// given. The drawing keeps, for each entity erased, what its erasure took out of other records and the objects that
        /// went with it (about 0.5 KB for one in a group with an extension dictionary), so that a program that erases and never
        /// brings anything back calls this to bound it: with the entities it may still bring back as <paramref name="keep"/>
        /// (an OOPS set), or with none.
        /// </summary>
        /// <remarks>An entity erased that is not given still comes back with <see cref="UneraseObjects(IEnumerable{DxfEntity})"/>, with its handle and
        /// its place but not listed by the groups that listed it and without its extension dictionary.</remarks>
        /// <param name="keep">The entities whose groups, reactors and objects are kept; null or none to let go of all.</param>
        public void ForgetUnerase(IEnumerable<DxfEntity> keep)
        {
            var handles = new HashSet<ulong>();

            if (keep != null)
            {
                foreach (DxfEntity entity in keep)
                {
                    DxfItem item = entity?.Item;

                    if (item != null && item.File == File && item.IsRemoved && item.Piece != null)
                    {
                        File.NoteHandles(item, handles);
                    }
                }
            }

            File.ForgetUnerase(handles);
        }

        /// <summary>The number of pointers and objects kept to bring erased entities back, for the tests.</summary>
        internal int UnerasePending => File.UnerasePending;
    }
}
