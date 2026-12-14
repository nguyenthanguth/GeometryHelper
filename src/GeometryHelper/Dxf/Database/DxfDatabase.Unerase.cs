using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    // Bringing erased entities back, as AutoCAD's OOPS does.
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Brings entities of this drawing that were erased back, as AutoCAD's OOPS does: each with its own handle, owner and
        /// records, so that what pointed at the handle points at the entity again, at the end of the block it was erased from.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What <see cref="DxfEntity.Erase"/> took away when the file was saved or its text asked for comes back too: the entity
        /// is listed again by the GROUPs that listed it (at its place among their members), by the lists of reactors that
        /// held it, by the SORTENTSTABLE and the dictionaries that named it, and the objects that went with it, such as its
        /// extension dictionary and a dimension's DIMASSOC, are written again with their handles. The handles of its records,
        /// a POLYLINE's vertices and end and an INSERT's attributes among them, are given back, and <c>$HANDSEED</c> stays as
        /// it was. A LINE 100 long with the handle 2F in a GROUP of two lines, erased, the drawing saved and then brought back,
        /// is the LINE 2F again in that GROUP.
        /// </para>
        /// <para>
        /// The entity objects are the same objects: the <see cref="DxfEntity"/> that was erased reads as the entity from then
        /// on, and is not erased. Only what <see cref="DxfEntity.Erase"/> does for every entity is undone: the other columns
        /// of an MTEXT that was erased with them, and the overrides a viewport's layers kept, are not, so a viewport is refused.
        /// Entities erased by one call come back by one call, which reads the file once: bringing back 10 000 of them one at a
        /// time would read it 10 000 times.
        /// </para>
        /// </remarks>
        /// <param name="entities">The entities, each once, erased from this drawing and not since moved to another block.</param>
        /// <exception cref="ArgumentNullException">Thrown when the entities are null.</exception>
        /// <exception cref="ArgumentException">Thrown when an entity is null, given twice, not erased, of another drawing, a
        /// viewport, a record that follows another (a VERTEX or an ATTRIB), or of a block erased too; nothing is brought back
        /// then.</exception>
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

                DxfItem item = entity.Item;

                if (item == null || item.File != File || item.Parent != null)
                {
                    throw new ArgumentException(
                        "The "
                            + entity.GetType().Name
                            + " is not an entity of this drawing, or belongs to the entity it follows.",
                        nameof(entities)
                    );
                }

                if (!entity.IsErased || item.Space == null || !File.CanUnerase(item))
                {
                    throw new ArgumentException(
                        "The "
                            + item.Type
                            + " "
                            + (item.Handle ?? string.Empty)
                            + " is not erased, or went by another way than Erase.",
                        nameof(entities)
                    );
                }

                if (entity is DxfViewport || item.Space.Record != null && item.Space.Record.Gone)
                {
                    throw new ArgumentException(
                        "The "
                            + item.Type
                            + " "
                            + (item.Handle ?? string.Empty)
                            + " is a viewport, or of a block erased: it is not brought back.",
                        nameof(entities)
                    );
                }

                if (!seen.Add(item))
                {
                    throw new ArgumentException(
                        "The " + item.Type + " " + (item.Handle ?? string.Empty) + " is given twice.",
                        nameof(entities)
                    );
                }

                list.Add(entity);
                items.Add(item);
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
        }
    }
}
