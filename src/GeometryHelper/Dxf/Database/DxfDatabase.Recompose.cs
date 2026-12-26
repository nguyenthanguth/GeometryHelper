using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // AutoCAD saves a drawing of R2000 to R2007 keeping each annotation scale but the default only as a copy of the entity:
    // the entity is written as an INSERT, of its handle, of an anonymous block holding one copy for each scale, the default
    // first, each on a layer "<layer> @ <n>" whose extension dictionary names the scale and the layer; a dictionary entry
    // ACDB_RECOMPOSE_DATA lists what was taken apart. An entity of one scale, not the default of the drawing, is only moved
    // to such a layer. AutoCAD puts them together on opening, and so is done here, as it does it.
    public sealed partial class DxfDatabase
    {
        private const string RecomposeList = "ACDB_RECOMPOSE_DATA";
        private const string DecompositionLayer = "AcadAnnotativeDecomposition";
        private const string LayerScaleRecord = "ASDK_XREC_ANNO_SCALE_INFO";

        // The xdata an INSERT of a decomposition carries: one of these, for an entity, an MTEXT and an ATTDEF.
        private static readonly string[] DecompositionApplications =
        {
            "AcadAnnotativeDecomposition",
            "AcadAnnotativeMTextDecomposition",
            "AcadAnnotativeAttdefDecomposition",
        };

        // What a decomposition layer stands for.
        private sealed class ScaledLayer
        {
            internal DxfLayerTableRecord Record;
            internal DxfItem Scale;
            internal string Original;
        }

        /// <summary>
        /// Puts together the annotative entities of a drawing that keeps them as a decomposition, and takes the decomposition
        /// away: an entity whose copies do not fit is left as it stands, and a warning says which and why.
        /// </summary>
        private void Recompose(bool ofDwg)
        {
            if (!File.Supports(1015) || !File.HoldsObjects)
            {
                return;
            }

            // The layers first: they are cheap to walk, where finding an object by its handle indexes the whole drawing,
            // which every drawing with a list, of table styles for one, would pay for as it opens.
            Dictionary<string, ScaledLayer> layers = ScaledLayers();

            if (layers.Count == 0)
            {
                return;
            }

            string listHandle = File.RootEntry(RecomposeList);
            var list = listHandle == null ? null : Found(listHandle) as DxfXrecord;

            if (list == null)
            {
                return;
            }

            var entities = new List<DxfEntity>();
            var inserted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfTypedValue group in list.Data)
            {
                if (group.TypeCode != 330 || !(Found(group.Value.Trim()) is DxfEntity entity) || entity.IsErased)
                {
                    continue;
                }

                entities.Add(entity);

                if (entity is DxfBlockReference insert && IsDecomposition(insert))
                {
                    inserted.TryGetValue(insert.Name, out int count);
                    inserted[insert.Name] = count + 1;
                }
            }

            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var left = new List<string>();

            foreach (DxfEntity entity in entities)
            {
                string handle = entity.Handle;
                string why = null;
                bool put;

                if (entity is DxfBlockReference insert && IsDecomposition(insert))
                {
                    put = inserted[insert.Name] == 1;
                    why = put ? null : "its block is inserted more than once";
                    put = put && TryRecompose(insert, layers, ofDwg, out why);
                }
                else if (layers.TryGetValue(entity.Layer, out ScaledLayer layer))
                {
                    put = TryRecomposeSingle(entity, layer, ofDwg, out why);
                }
                else
                {
                    continue;
                }

                if (put)
                {
                    done.Add(handle);
                }
                else
                {
                    left.Add(handle + " (" + why + ")");
                }
            }

            if (done.Count > 0)
            {
                list.Data = list
                    .Data.Where(group => group.TypeCode != 330 || !done.Contains(group.Value.Trim()))
                    .ToList();
                TakeAway(layers.Values.Select(layer => layer.Record).ToList());
            }

            if (left.Count > 0)
            {
                File.Warn(
                    "An annotative entity saved as a decomposition was left as it stands, its copies not fitting: "
                        + string.Join(", ", left.Take(5))
                        + (left.Count > 5 ? " and " + (left.Count - 5) + " more" : string.Empty)
                        + "."
                );
            }
        }

        // The layers of the decomposition go, once the viewports of the layouts, which freeze those of the other scales, no
        // longer name them; one an entity is still on stays, frozen where it was.
        private void TakeAway(List<DxfLayerTableRecord> layers)
        {
            List<DxfLayerTableRecord> emptied = layers.Where(layer => !layer.IsUsed).ToList();

            foreach (DxfLayout layout in Layouts)
            {
                foreach (DxfViewport viewport in layout.BlockTableRecord.OfType<DxfViewport>())
                {
                    viewport.ThawLayersInViewport(emptied);
                }
            }

            LayerTable.EraseUnreferenced(emptied);
        }

        // The layers of the decomposition, by name, with the scale and the layer each stands for, in the table's order.
        private Dictionary<string, ScaledLayer> ScaledLayers()
        {
            var layers = new Dictionary<string, ScaledLayer>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfLayerTableRecord record in LayerTable)
            {
                if (
                    record.GetXDataForApplication(DecompositionLayer) == null
                    || record.ExtensionDictionary == null
                    || !record.ExtensionDictionary.Contains(LayerScaleRecord)
                    || !(record.ExtensionDictionary.GetAt(LayerScaleRecord) is DxfXrecord info)
                )
                {
                    continue;
                }

                string[] handles = info
                    .Data.Where(group => group.TypeCode == 340)
                    .Select(group => group.Value.Trim())
                    .ToArray();

                if (
                    handles.Length == 2
                    && File.ObjectItem(handles[0]) is DxfItem scale
                    && scale.Type == "SCALE"
                    && Found(handles[1]) is DxfLayerTableRecord original
                )
                {
                    layers[record.Name] = new ScaledLayer
                    {
                        Record = record,
                        Scale = scale,
                        Original = original.Name,
                    };
                }
            }

            return layers;
        }

        private DxfDBObject Found(string handle) => TryGetObject(handle, out DxfDBObject found) ? found : null;

        private static bool IsDecomposition(DxfEntity entity) =>
            DecompositionApplications.Any(name => entity.GetXDataForApplication(name) != null);

        private bool TryRecompose(
            DxfBlockReference insert,
            Dictionary<string, ScaledLayer> layers,
            bool ofDwg,
            out string why
        )
        {
            DxfBlockTableRecord block = BlockTable.Has(insert.Name) ? BlockTable[insert.Name] : null;
            List<DxfEntity> copies = block?.ToList();

            if (copies == null || copies.Count == 0)
            {
                why = "its block is empty";
                return false;
            }

            Tolerance tolerance = Tolerance.Global;
            GeoVector3 factors = insert.ScaleFactors;

            if (
                !insert.Position.IsEqualTo(GeoPoint3.Origin, tolerance)
                || Math.Abs(insert.Rotation) > tolerance.EqualAngleRad
                || !new GeoPoint3(factors.X, factors.Y, factors.Z).IsEqualTo(new GeoPoint3(1.0, 1.0, 1.0), tolerance)
            )
            {
                why = "its block is inserted moved, turned or scaled";
                return false;
            }

            if (insert.ExtensionDictionary != null && insert.ExtensionDictionary.Count > 0)
            {
                why = "the INSERT holds objects of its own";
                return false;
            }

            var scales = new HashSet<DxfItem>();
            var of = new List<ScaledLayer>();

            foreach (DxfEntity copy in copies)
            {
                if (!layers.TryGetValue(copy.Layer, out ScaledLayer layer))
                {
                    why = "a copy is on the layer " + copy.Layer + ", which names no scale";
                    return false;
                }

                if (!string.Equals(layer.Original, insert.Layer, StringComparison.OrdinalIgnoreCase))
                {
                    why = "a copy stands for the layer " + layer.Original + " and the INSERT is on " + insert.Layer;
                    return false;
                }

                if (!scales.Add(layer.Scale))
                {
                    why = "two copies are of one scale";
                    return false;
                }

                if (
                    copy.Item.Type != copies[0].Item.Type
                    || Said(copy, 1) != Said(copies[0], 1)
                    || Said(copy, 3) != Said(copies[0], 3)
                    || Said(copy, 62) != Said(copies[0], 62)
                )
                {
                    why = "its copies are not copies of one entity";
                    return false;
                }

                of.Add(layer);
            }

            // The contexts are made of the copies while they stand in the file.
            DxfEntity first = copies[0];
            bool held = first is DxfBlockReference;
            var contexts = new List<Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>>>();
            var attributes =
                new SortedDictionary<int, List<Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>>>>();

            for (int c = 0; c < copies.Count; c++)
            {
                var scale = new DxfAnnotationScale(of[c].Scale);
                string type;
                List<KeyValuePair<int, string>> groups;

                if (held)
                {
                    DxfItem item = copies[c].Item;
                    int records = File.RecordCount(item);

                    if (
                        records != File.RecordCount(first.Item)
                        || !DxfDBObject.TryOwnContext(item, out type, out groups)
                    )
                    {
                        why = "a copy of an INSERT holds no context, or other attributes";
                        return false;
                    }

                    for (int r = 1; r < records; r++)
                    {
                        if (
                            File.RecordType(item, r) == "ATTRIB"
                            && DxfDBObject.TryOwnContext(File.FollowerOf(item, r), out string own, out var said)
                        )
                        {
                            if (!attributes.TryGetValue(r, out var of1))
                            {
                                attributes.Add(
                                    r,
                                    of1 = new List<Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>>>()
                                );
                            }

                            of1.Add(Tuple.Create(scale, own, said));
                        }
                    }
                }
                else if (!copies[c].TryCopyContext(ofDwg, out type, out groups, out why))
                {
                    return false;
                }

                contexts.Add(Tuple.Create(scale, type, groups));
            }

            why = null;

            // The reactors of the copy and those of the INSERT that are objects of the file still.
            var reactors = new List<string>(first.GetPersistentReactorIds());
            reactors.AddRange(insert.GetPersistentReactorIds().Where(id => Found(id) != null));
            var kept = new List<DxfTypedValue>(insert.XData);
            string copied = first.Handle;
            DxfDBDictionary dictionary = first.ExtensionDictionary;
            string dictionaryHandle = dictionary?.Handle;

            if (dictionary != null)
            {
                File.Repoint(dictionary.Item, copied, insert.Handle);

                foreach (DxfDBDictionaryEntry entry in dictionary.ToList())
                {
                    if (entry.Key == "ACAD_DIMASSOC" && entry.Value != null)
                    {
                        File.Repoint(entry.Value.Item, copied, insert.Handle);
                    }
                }
            }

            List<DxfFile.Rec> records0 = File.RecordsInPlaceOf(
                insert.Item,
                first.Item,
                insert.Layer,
                reactors,
                dictionaryHandle
            );

            // The copy gives its dictionary up before its block goes, so that the dictionary does not go with it.
            if (dictionary != null)
            {
                File.SetExtensionDictionary(first.Item, null);
            }

            DxfItem stands = insert.Item;
            var gone = new HashSet<string>(copies.Select(copy => copy.Handle), StringComparer.OrdinalIgnoreCase);
            block.Remove();
            File.PutInPlaceOf(stands, records0);

            DxfEntity made = DxfEntity.Of(stands);

            // The INSERT's own extended data of applications the copy has none of.
            string application = null;
            var others = new List<DxfTypedValue>();

            foreach (DxfTypedValue group in kept)
            {
                if (group.TypeCode == 1001)
                {
                    application = group.Value.Trim();

                    if (
                        DecompositionApplications.Contains(application)
                        || made.GetXDataForApplication(application) != null
                    )
                    {
                        application = null;
                    }
                }

                if (application != null)
                {
                    others.Add(group);
                }
            }

            if (others.Count > 0)
            {
                made.WriteXData(others, false);
            }

            made.MarkRecomposed();

            if (made is DxfHatch)
            {
                React(stands, gone);
            }

            // An INSERT's context stands already, being the default's own; the others are added. AutoCAD 2021 writes the
            // one that stands as of its own version (70 of 4).
            if (held)
            {
                DxfDBObject.UpgradeContext(stands);
                WriteCopyContexts(stands, contexts.Skip(1));

                foreach (var attribute in attributes)
                {
                    DxfItem follower = File.FollowerOf(stands, attribute.Key);
                    DxfDBObject.UpgradeContext(follower);
                    WriteCopyContexts(follower, attribute.Value.Skip(1));
                }
            }
            else
            {
                WriteCopyContexts(stands, contexts);
            }

            return true;
        }

        // The entities that bound a HATCH put together react to it, as they reacted to its copies.
        private void React(DxfItem hatch, HashSet<string> gone)
        {
            bool boundary = false;

            foreach (DxfTypedValue group in File.GroupsOf(hatch))
            {
                boundary |= group.TypeCode == 97;

                if (boundary && group.TypeCode == 330 && Found(group.Value.Trim()) is DxfEntity entity)
                {
                    File.React(entity.Item, hatch.Handle, gone);
                }
            }
        }

        // An entity of one scale, which is only moved to the layer of its scale.
        private bool TryRecomposeSingle(DxfEntity entity, ScaledLayer layer, bool ofDwg, out string why)
        {
            why = null;

            if (!DxfDBObject.HoldsContexts(entity.Item))
            {
                if (entity is DxfBlockReference)
                {
                    why = "an INSERT holding no context";
                    return false;
                }

                if (!entity.TryCopyContext(ofDwg, out string type, out var groups, out why))
                {
                    return false;
                }

                string original = layer.Original;
                entity.Layer = original;
                entity.MarkRecomposed();
                WriteCopyContexts(
                    entity.Item,
                    new[] { Tuple.Create(new DxfAnnotationScale(layer.Scale), type, groups) }
                );
                return true;
            }

            entity.Layer = layer.Original;
            return true;
        }

        // The values of a group of an entity's record before its extended data, joined: what its copies share.
        private static string Said(DxfEntity entity, int code) =>
            string.Join(
                "\n",
                entity
                    .Item.File.GroupsOf(entity.Item)
                    .TakeWhile(group => group.TypeCode < 1000)
                    .Where(group => group.TypeCode == code)
                    .Select(group => group.Value)
            );

        private static void WriteCopyContexts(
            DxfItem owner,
            IEnumerable<Tuple<DxfAnnotationScale, string, List<KeyValuePair<int, string>>>> contexts
        )
        {
            var all = contexts.ToList();

            if (all.Count > 0)
            {
                DxfDBObject.WriteCopyContexts(owner, all);
            }
        }
    }
}
