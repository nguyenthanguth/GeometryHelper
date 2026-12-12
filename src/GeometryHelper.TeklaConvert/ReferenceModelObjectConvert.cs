using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GeometryHelper;
using GeometryHelper.Geometry;
using GeometryHelper.IfcConvert.Core;
using GeometryHelper.IfcConvert.Models;
using Tekla.Structures;
using Tekla.Structures.Model;

namespace GeometryHelper.TeklaConvert
{
    /// <summary>
    /// Reads the objects of Tekla IFC reference models into <see cref="GeoSolid3"/> bodies, in the current work plane.
    /// <para>
    /// A reference object carries the GlobalId of its IFC product in the <c>EXTERNAL.GUID</c> report property, and
    /// that GlobalId is what GeometryHelper.IfcConvert looks products up by. Objects are grouped by the reference
    /// model they belong to rather than by file: one IFC file inserted twice is placed twice, while it is parsed
    /// once. Placement, scale and the default options are those of <see cref="ReferenceModelConvert"/>.
    /// </para>
    /// <para>
    /// An object with no GlobalId, one its file does not hold, one that cannot be converted, and every object of a
    /// reference model that is not IFC or cannot be read, are left out rather than thrown on, and written to
    /// <see cref="GeometryHelperLog"/>. An object given twice is returned once, and the rest keep the order they were
    /// given in.
    /// </para>
    /// </summary>
    public static class ReferenceModelObjectConvert
    {
        private const string GuidProperty = "EXTERNAL.GUID";

        /// <summary>
        /// Gets the IFC GlobalId of a reference object, from its <c>EXTERNAL.GUID</c> report property.
        /// </summary>
        /// <param name="referenceObject">The reference object.</param>
        /// <returns>The GlobalId, or null when the object has none (an object of a DWG reference model, for one).</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="referenceObject"/> is null.</exception>
        public static string GetIfcGuid(this ReferenceModelObject referenceObject)
        {
            if (referenceObject == null)
            {
                throw new ArgumentNullException(nameof(referenceObject));
            }

            string guid = string.Empty;

            return referenceObject.GetReportProperty(GuidProperty, ref guid) ? CleanGuid(guid) : null;
        }

        /// <summary>
        /// Gets the IFC GlobalIds of many reference objects at once, from their <c>EXTERNAL.GUID</c> report property.
        /// </summary>
        /// <param name="referenceObjects">The reference objects, for example those selected in the model.</param>
        /// <returns>
        /// One entry for each object given, in the order given, each what <see cref="GetIfcGuid"/> gives for it: the
        /// GlobalId, or null where the object has none. A null object has a null entry. An empty collection gives an empty
        /// array.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="referenceObjects"/> is null.</exception>
        /// <remarks>
        /// <see cref="GetIfcGuid"/> asks Tekla once for each object, and each ask is a round trip to the running Tekla.
        /// In the 2025 and 2026 builds this asks once for all of them (<c>Model.GetReportPropertyStr</c>): 3 000 objects of
        /// steel_BF.ifc (a 29 MB file of 21,754 physical products) took 0.8 to 1.0 s one by one and 0.4 to 0.5 s together
        /// on Tekla 2025, and 300 took 70 to 80 ms and 35 to 55 ms. The answers are the same. Should Tekla answer for a
        /// different number of objects than it was asked about, which would leave the answers impossible to match to the
        /// objects, the objects are asked for one by one instead, and a Warn line says so. The Open API of Tekla 2020 has no call for many
        /// objects at once, so the 2020 build asks for each in turn, as <see cref="GetIfcGuid"/> does.
        /// </remarks>
        public static string[] GetIfcGuids(this IEnumerable<ReferenceModelObject> referenceObjects)
        {
            if (referenceObjects == null)
            {
                throw new ArgumentNullException(nameof(referenceObjects));
            }

            ReferenceModelObject[] objects = referenceObjects.ToArray();
            string[] guids = new string[objects.Length];

#if TeklaVersion2020
            for (int i = 0; i < objects.Length; i++)
            {
                guids[i] = objects[i]?.GetIfcGuid();
            }
#else
            // A null object is not asked for, so the positions of the others are kept.
            List<int> positions = new List<int>(objects.Length);
            List<Identifier> identifiers = new List<Identifier>(objects.Length);
            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null)
                {
                    positions.Add(i);
                    identifiers.Add(objects[i].Identifier);
                }
            }

            if (identifiers.Count > 0)
            {
                List<string> values = new Model().GetReportPropertyStr(identifiers, GuidProperty);
                if (!PlaceGuids(values, positions, guids))
                {
                    GeometryHelperLog.Warn(
                        $"Tekla gave {(values == null ? "no" : values.Count.ToString())} values of {GuidProperty} for {positions.Count} reference objects; asking for each object in turn."
                    );
                    foreach (int position in positions)
                    {
                        guids[position] = objects[position].GetIfcGuid();
                    }
                }
            }
#endif

            return guids;
        }

        /// <summary>
        /// Puts the answers of Tekla, one for each object it was asked about, at the positions those objects had in the
        /// list given, cleaned as <see cref="GetIfcGuid"/> cleans one. Places nothing and gives false when Tekla answers
        /// for another number of objects than it was asked about, since matching the answers to the objects would be a
        /// guess; the caller then asks for each object in turn.
        /// </summary>
        /// <returns>True when the answers were placed.</returns>
        internal static bool PlaceGuids(IReadOnlyList<string> values, IReadOnlyList<int> positions, string[] guids)
        {
            if (values == null || values.Count != positions.Count)
            {
                return false;
            }

            for (int i = 0; i < positions.Count; i++)
            {
                guids[positions[i]] = CleanGuid(values[i]);
            }

            return true;
        }

        /// <summary>
        /// The GlobalId a report property value stands for: trimmed, and null when it is blank.
        /// </summary>
        internal static string CleanGuid(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>
        /// Converts one reference object into bodies in the current work plane.
        /// </summary>
        /// <param name="referenceObject">The reference object.</param>
        /// <param name="options">
        /// The conversion settings. Null means <see cref="IfcConvertOptions.CreateTeklaDefault"/>, which is not
        /// <c>new IfcConvertOptions()</c>: an assembly returns its parts. See
        /// <see cref="ReferenceModelConvert.CreateIfcConvertOptions"/>.
        /// </param>
        /// <returns>The bodies of the object's IFC product; empty when it cannot be converted.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="referenceObject"/> is null.</exception>
        public static GeoSolid3[] ToGeoSolids(
            this ReferenceModelObject referenceObject,
            IfcConvertOptions options = null
        )
        {
            if (referenceObject == null)
            {
                throw new ArgumentNullException(nameof(referenceObject));
            }

            return ToGeoSolids(new[] { referenceObject }, options);
        }

        /// <summary>
        /// Converts reference objects, of any number of reference models and IFC files, into bodies in the current
        /// work plane.
        /// </summary>
        /// <param name="referenceObjects">The reference objects, for example those selected in the model.</param>
        /// <param name="options">
        /// The conversion settings. Null means <see cref="IfcConvertOptions.CreateTeklaDefault"/>, which is not
        /// <c>new IfcConvertOptions()</c>: an assembly returns its parts. See
        /// <see cref="ReferenceModelConvert.CreateIfcConvertOptions"/>.
        /// </param>
        /// <returns>The bodies that could be read. An IFC product can have several; see <see cref="ToIfcGeometries"/> to tell whose they are.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="referenceObjects"/> is null.</exception>
        public static GeoSolid3[] ToGeoSolids(
            this IEnumerable<ReferenceModelObject> referenceObjects,
            IfcConvertOptions options = null
        )
        {
            return ToIfcGeometries(referenceObjects, options).SelectMany(g => g.Solids).ToArray();
        }

        /// <summary>
        /// Converts reference objects into the whole geometry of their IFC products, in the current work plane:
        /// bodies and open surfaces, with the GlobalId, name, type and conversion warnings of each product.
        /// </summary>
        /// <param name="referenceObjects">The reference objects, for example those selected in the model.</param>
        /// <param name="options">
        /// The conversion settings. Null means <see cref="IfcConvertOptions.CreateTeklaDefault"/>, which is not
        /// <c>new IfcConvertOptions()</c>: an assembly returns its parts. See
        /// <see cref="ReferenceModelConvert.CreateIfcConvertOptions"/>.
        /// </param>
        /// <returns>
        /// One entry per product that could be read, in the order the objects were given; an object given twice comes
        /// back once. A product with no body of its own comes back empty (<see cref="IfcProductGeometry.IsEmpty"/>)
        /// rather than being left out.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="referenceObjects"/> is null.</exception>
        /// <remarks>
        /// <see cref="IfcProductGeometry.GlobalId"/> leads back to the Tekla object through
        /// <c>ReferenceModel.GetReferenceModelObjectByExternalGuid</c>, and <see cref="IfcProductGeometry.Placement"/>
        /// is the product's own frame, carried into the current work plane as well. A file that has not been read yet is
        /// read by this call (6 to 9 s for the 114 MB B5F_steel_BF.ifc), with no progress and no way to cancel: to have those,
        /// read it first with <see cref="IfcStoreCache.GetOrCreate(string, IProgress{IfcConvertProgress}, System.Threading.CancellationToken)"/>
        /// on the path <see cref="ReferenceModelConvert.GetIfcFilePath"/> gives, and this call finds it in the cache.
        /// </remarks>
        public static IReadOnlyList<IfcProductGeometry> ToIfcGeometries(
            this IEnumerable<ReferenceModelObject> referenceObjects,
            IfcConvertOptions options = null
        )
        {
            if (referenceObjects == null)
            {
                throw new ArgumentNullException(nameof(referenceObjects));
            }

            // Tekla first: the reference model and GlobalId of every object, in the order given.
            List<(int ReferenceModelId, string Guid)> requests = new List<(int ReferenceModelId, string Guid)>();
            List<ReferenceModel> referenceModels = new List<ReferenceModel>();
            int objectCount = 0;
            int withoutReferenceModel = 0;
            int withoutGuid = 0;

            foreach (ReferenceModelObject referenceObject in referenceObjects)
            {
                if (referenceObject == null)
                {
                    continue;
                }

                objectCount++;

                try
                {
                    ReferenceModel referenceModel = referenceObject.GetReferenceModel();
                    if (referenceModel == null)
                    {
                        withoutReferenceModel++;
                        continue;
                    }

                    string guid = referenceObject.GetIfcGuid();
                    if (guid == null)
                    {
                        withoutGuid++;
                        continue;
                    }

                    requests.Add((referenceModel.Identifier.ID, guid));
                    referenceModels.Add(referenceModel);
                }
                catch (Exception exception)
                {
                    // An object Tekla cannot describe is left out.
                    GeometryHelperLog.Warn(
                        $"Reference object {referenceObject.Identifier.ID} could not be read from Tekla; it is left out.",
                        exception
                    );
                }
            }

            // Counted rather than written one by one: a selection in a DWG reference model can hold thousands of these.
            if (withoutReferenceModel > 0)
            {
                GeometryHelperLog.Debug(
                    $"{withoutReferenceModel} reference object(s) have no reference model; they are left out."
                );
            }

            if (withoutGuid > 0)
            {
                GeometryHelperLog.Debug(
                    $"{withoutGuid} reference object(s) have no IFC GlobalId (EXTERNAL.GUID), as the objects of a reference model that is not IFC do; they are left out."
                );
            }

            Dictionary<int, ReferenceModelConvert.Frame> frames = ReferenceModelConvert.ReadFrames(
                referenceModels,
                options,
                false
            );

            // Then the IFC files, which need nothing more from Tekla.
            List<IfcProductGeometry> geometries = ConvertRequests(requests, frames);
            GeometryHelperLog.Info(
                $"ReferenceModelObjectConvert: {geometries.Count} IFC products from {objectCount} reference objects."
            );
            return geometries;
        }

        /// <summary>
        /// Converts the product with each GlobalId in the file of its reference model and carries it into the work
        /// plane. Requests whose reference model has no frame, whose file cannot be read, or whose product is missing
        /// or fails, are left out; a request repeated for the same reference model is served once.
        /// </summary>
        internal static List<IfcProductGeometry> ConvertRequests(
            IEnumerable<(int ReferenceModelId, string Guid)> requests,
            IReadOnlyDictionary<int, ReferenceModelConvert.Frame> frames
        )
        {
            // Each object once, in the order given, its file opened when first asked for.
            var work = new List<(string Guid, ReferenceModelConvert.Frame Frame, IfcStoreCache Cache)>();
            HashSet<(int, string)> done = new HashSet<(int, string)>();
            Dictionary<int, IfcStoreCache> caches = new Dictionary<int, IfcStoreCache>();

            foreach ((int referenceModelId, string guid) in requests)
            {
                if (
                    guid == null
                    || !frames.TryGetValue(referenceModelId, out ReferenceModelConvert.Frame frame)
                    || !done.Add((referenceModelId, guid))
                )
                {
                    continue;
                }

                if (!caches.TryGetValue(referenceModelId, out IfcStoreCache cache))
                {
                    cache = ReferenceModelConvert.TryOpen(frame.IfcFilePath);
                    caches[referenceModelId] = cache;
                }

                if (cache != null)
                {
                    work.Add((guid, frame, cache));
                }
            }

            // The objects do not depend on one another, so those of a file read into memory are converted and carried
            // into the work plane on every core at once, and gathered back in the order given. A file xBIM keeps on
            // disk is read one object at a time. Each is converted under the tolerance in force here, a scope the
            // caller opened included, which the other threads would not see otherwise.
            var converted = new IfcProductGeometry[work.Count];
            Tolerance tolerance = Tolerance.Global;

            Parallel.For(0, work.Count, i =>
            {
                if (work[i].Cache.IsInMemory)
                {
                    using (Tolerance.Use(tolerance))
                    {
                        converted[i] = ConvertOne(work[i].Guid, work[i].Frame, work[i].Cache);
                    }
                }
            });

            for (int i = 0; i < work.Count; i++)
            {
                if (!work[i].Cache.IsInMemory)
                {
                    converted[i] = ConvertOne(work[i].Guid, work[i].Frame, work[i].Cache);
                }
            }

            return converted.Where(geometry => geometry != null).ToList();
        }

        /// <summary>
        /// Converts the product with one GlobalId and carries it into the work plane; null, and logged, when the file
        /// does not hold it or it fails.
        /// </summary>
        private static IfcProductGeometry ConvertOne(
            string guid,
            ReferenceModelConvert.Frame frame,
            IfcStoreCache cache
        )
        {
            IfcProductGeometry geometry;
            try
            {
                geometry = cache.GetGeometry(guid, frame.Options);
            }
            catch (Exception exception)
            {
                GeometryHelperLog.Warn(
                    $"{guid} in '{frame.IfcFilePath}' could not be converted; it is left out.",
                    exception
                );
                return null;
            }

            if (geometry == null)
            {
                GeometryHelperLog.Debug($"{guid} is not in '{Path.GetFileName(frame.IfcFilePath)}'; it is left out.");
                return null;
            }

            return ReferenceModelConvert.TransformGeometry(geometry, frame.IfcToWorkPlane, frame.Options.Tolerance);
        }
    }
}
