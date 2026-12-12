using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using GeometryHelper.Geometry;
using GeometryHelper.IfcConvert.Converters.Internal;
using GeometryHelper.IfcConvert.Models;
using Xbim.Common;
using Xbim.Common.Configuration;
using Xbim.Ifc;
using Xbim.Ifc4.Interfaces;
using Xbim.IO.Memory;

namespace GeometryHelper.IfcConvert.Core.Internal
{
    /// <summary>
    /// Encapsulated xBIM session implementation.
    /// Loaded dynamically by <see cref="IfcStoreCache"/> after module initializers have executed.
    /// </summary>
    internal sealed class XbimIfcSession : IIfcSession
    {
        private bool _disposed;
        private readonly IfcStore _store;
        private readonly string _filePath;
        private readonly Dictionary<string, IIfcProduct> _productsByGuid;

        /// <summary>
        /// GlobalIds shared by more than one product. Only the first product with such an id is indexed.
        /// </summary>
        public IReadOnlyList<string> DuplicateGlobalIds { get; }

        // Geometry cache: key = "guid|optionsCacheKey" -> converted geometry
        // Eliminates redundant xBIM engine calls for repeated access to the same product with same options.
        // Values are Lazy so that concurrent callers asking for the same key share one conversion:
        // ConcurrentDictionary.GetOrAdd may run its factory more than once under contention.
        private readonly ConcurrentDictionary<string, Lazy<IfcProductGeometry>> _geometryCache =
            new ConcurrentDictionary<string, Lazy<IfcProductGeometry>>(StringComparer.Ordinal);

        // Property cache: key = guid -> dict of pset name -> IfcPropertySet
        private readonly ConcurrentDictionary<
            string,
            Lazy<IReadOnlyDictionary<string, IfcPropertySet>>
        > _propertyCache = new ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<string, IfcPropertySet>>>(
            StringComparer.Ordinal
        );

        // The project's unit assignment and the property reader built on it, created on first use.
        private readonly Lazy<IfcUnits> _units;
        private readonly Lazy<PropertyReader> _propertyReader;

        public IfcStore Store => _store;
        public IReadOnlyDictionary<string, IIfcProduct> ProductsByGuid => _productsByGuid;

        public int ProductCount => _productsByGuid.Count;

        public bool IsInMemory => _store?.Model is MemoryModel;

        public string SchemaVersion => _store?.SchemaVersion.ToString() ?? string.Empty;

        public string OriginalLengthUnit => _units.Value.LengthUnitName;

        // xBIM sets up its services the first time a store asks for them, and takes no lock doing it: a store opened on
        // another thread meanwhile reads the list of services while it is written to, and throws "Collection was
        // modified". The first session sets them up before any store is opened, and sessions on other threads wait.
        static XbimIfcSession()
        {
            RuntimeHelpers.RunClassConstructor(typeof(IfcStore).TypeHandle);
            _ = XbimServices.Current.ServiceProvider;
        }

        public XbimIfcSession(
            string filePath,
            IProgress<IfcConvertProgress> progress = null,
            CancellationToken cancellationToken = default
        )
        {
            _filePath = filePath;
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _store = IfcStore.Open(filePath, null, null, OpeningReport(filePath, progress, cancellationToken));
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                // xBIM may wrap what the callback threw (it does reading a zipped file), so a read that fails once the
                // token is cancelled is the cancel.
                throw new OperationCanceledException(cancellationToken);
            }

            _units = new Lazy<IfcUnits>(() => new IfcUnits(_store));
            _propertyReader = new Lazy<PropertyReader>(() => new PropertyReader(_units.Value));

            try
            {
                progress?.Report(new IfcConvertProgress(IfcConvertPhase.Opening, filePath, 100, 100));
                cancellationToken.ThrowIfCancellationRequested();
                (_productsByGuid, DuplicateGlobalIds) = IndexProducts(_store, cancellationToken);
            }
            catch
            {
                // A file whose index was not finished (a cancelled read) is not kept open, nor cached.
                _store.Dispose();
                throw;
            }
        }

        public XbimIfcSession(IfcStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _filePath = store.FileName ?? string.Empty;
            _units = new Lazy<IfcUnits>(() => new IfcUnits(_store));
            _propertyReader = new Lazy<PropertyReader>(() => new PropertyReader(_units.Value));
            (_productsByGuid, DuplicateGlobalIds) = IndexProducts(_store, CancellationToken.None);
        }

        /// <summary>
        /// The callback xBIM calls with the percentage of the file read. It reports each new whole percent below 100
        /// (the constructor reports 100 when the read is over) and, once the token is cancelled, throws out of the read
        /// at the next call. Null, as the read has always been made, when there is nobody to report to and nothing to
        /// cancel.
        /// </summary>
        private static ReportProgressDelegate OpeningReport(
            string filePath,
            IProgress<IfcConvertProgress> progress,
            CancellationToken cancellationToken
        )
        {
            if (progress == null && !cancellationToken.CanBeCanceled)
            {
                return null;
            }

            int last = -1;
            return (percent, state) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                percent = Math.Max(0, Math.Min(100, percent));
                if (percent != last && percent < 100)
                {
                    last = percent;
                    progress?.Report(new IfcConvertProgress(IfcConvertPhase.Opening, filePath, percent, 100));
                }
            };
        }

        private static (Dictionary<string, IIfcProduct>, IReadOnlyList<string>) IndexProducts(
            IfcStore store,
            CancellationToken cancellationToken
        )
        {
            Dictionary<string, IIfcProduct> byGuid = new Dictionary<string, IIfcProduct>(StringComparer.Ordinal);
            HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
            int visited = 0;

            foreach (IIfcProduct product in store.Instances.OfType<IIfcProduct>())
            {
                if ((++visited & 255) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                string guid = product.GlobalId.ToString();
                if (string.IsNullOrWhiteSpace(guid))
                {
                    continue;
                }

                if (byGuid.ContainsKey(guid))
                {
                    duplicates.Add(guid);
                }
                else
                {
                    byGuid[guid] = product;
                }
            }

            return (byGuid, duplicates.ToList());
        }

        public IfcConvertOptions ResolveUnitOptions(IfcConvertOptions opts)
        {
            if (opts != null && opts.TargetUnit != LengthUnit.Original && _store?.ModelFactors != null)
            {
                double factorToMetres = _store.ModelFactors.LengthToMetresConversionFactor;
                double unitScale = 1.0;
                if (opts.TargetUnit == LengthUnit.Millimeters)
                {
                    unitScale = factorToMetres * 1000.0;
                }
                else if (opts.TargetUnit == LengthUnit.Meters)
                {
                    unitScale = factorToMetres;
                }

                if (Math.Abs(unitScale - 1.0) > 1e-9)
                {
                    IfcConvertOptions resolved = opts.Clone();
                    resolved.ScaleFactor = opts.ScaleFactor * unitScale;
                    resolved.TargetUnit = LengthUnit.Original;
                    return resolved;
                }
            }

            return opts;
        }

        private IfcProductGeometry GetCachedGeometry(string guid, IIfcProduct product, IfcConvertOptions options)
        {
            string cacheKey = guid + "|" + (options?.GetCacheKey() ?? string.Empty);
            return _geometryCache
                .GetOrAdd(cacheKey, _ => new Lazy<IfcProductGeometry>(() => product.ToProductGeometry(options)))
                .Value;
        }

        public GeoSolid3 GetSolid(string guid, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return null;
            }

            if (!_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                return null;
            }

            IfcProductGeometry geometry = GetCachedGeometry(guid, product, options);
            if (geometry.Solids.Count == 0)
            {
                return null;
            }

            return geometry.Solids.OrderByDescending(s => s.GetVolume()).FirstOrDefault();
        }

        public IReadOnlyList<GeoSolid3> GetSolids(string guid, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return Array.Empty<GeoSolid3>();
            }

            if (!_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                return Array.Empty<GeoSolid3>();
            }

            IfcProductGeometry geometry = GetCachedGeometry(guid, product, options);
            return geometry.Solids;
        }

        public IfcProductGeometry GetGeometry(string guid, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return null;
            }

            if (!_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                return null;
            }

            return GetCachedGeometry(guid, product, options);
        }

        public IReadOnlyList<GeoSphere3> GetSpheres(string guid, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(guid) || !_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                GeometryHelperLog.Info(
                    $"IfcStoreCache.GetSpheres: {(string.IsNullOrWhiteSpace(guid) ? "no GlobalId was given" : guid + " is not a product of the file")}; no ball."
                );
                return Array.Empty<GeoSphere3>();
            }

            List<GeoSphere3> spheres = product.ToGeoSpheres(options);
            GeometryHelperLog.Info(
                $"IfcStoreCache.GetSpheres: {guid} ({IfcTypeNames.GetName(product)}) has {spheres.Count} ball(s)."
            );
            return spheres;
        }

        public IReadOnlyList<GeoSpline3> GetSplines(string guid, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(guid) || !_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                GeometryHelperLog.Info(
                    $"IfcStoreCache.GetSplines: {(string.IsNullOrWhiteSpace(guid) ? "no GlobalId was given" : guid + " is not a product of the file")}; no spline."
                );
                return Array.Empty<GeoSpline3>();
            }

            List<GeoSpline3> splines = product.ToGeoSplines(options);
            GeometryHelperLog.Info(
                $"IfcStoreCache.GetSplines: {guid} ({IfcTypeNames.GetName(product)}) has {splines.Count} spline(s)."
            );
            return splines;
        }

        public IReadOnlyList<GeoSolid3> GetSolidsByType(string ifcTypeName, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(ifcTypeName))
            {
                return Array.Empty<GeoSolid3>();
            }

            List<GeoSolid3> list = new List<GeoSolid3>();
            foreach (KeyValuePair<string, IIfcProduct> kv in _productsByGuid)
            {
                if (MatchesIfcType(kv.Value, ifcTypeName))
                {
                    list.AddRange(GetCachedGeometry(kv.Key, kv.Value, options).Solids);
                }
            }

            return list;
        }

        public IReadOnlyList<IfcProductGeometry> GetGeometriesByType(string ifcTypeName, IfcConvertOptions options)
        {
            if (string.IsNullOrWhiteSpace(ifcTypeName))
            {
                return Array.Empty<IfcProductGeometry>();
            }

            List<IfcProductGeometry> list = new List<IfcProductGeometry>();
            foreach (KeyValuePair<string, IIfcProduct> kv in _productsByGuid)
            {
                if (MatchesIfcType(kv.Value, ifcTypeName))
                {
                    list.Add(GetCachedGeometry(kv.Key, kv.Value, options));
                }
            }

            return list;
        }

        /// <summary>
        /// Products visited by model-wide queries: physical elements only, unless the options ask for everything.
        /// </summary>
        private IEnumerable<KeyValuePair<string, IIfcProduct>> ModelWideProducts(IfcConvertOptions options)
        {
            bool includeAll = options?.IncludeNonPhysicalProducts ?? false;
            return includeAll ? _productsByGuid : _productsByGuid.Where(kv => IfcTypeNames.IsPhysical(kv.Value));
        }

        public IReadOnlyList<GeoSolid3> GetAllSolids(IfcConvertOptions options)
        {
            return GetAllGeometries(options, null, CancellationToken.None)
                .SelectMany(geometry => geometry.Solids)
                .ToList();
        }

        /// <summary>
        /// Every product model-wide queries visit, converted, in the order <see cref="EnumerateGeometries"/> gives them.
        /// </summary>
        public IReadOnlyList<IfcProductGeometry> GetAllGeometries(
            IfcConvertOptions options,
            IProgress<IfcConvertProgress> progress,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            KeyValuePair<string, IIfcProduct>[] products = ModelWideProducts(options).ToArray();
            var geometries = new IfcProductGeometry[products.Length];
            Action reportOneDone = ProductsDoneReporter(products.Length, progress);

            if (!IsInMemory)
            {
                // A file xBIM keeps in a database on disk is read one product at a time.
                for (int i = 0; i < products.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    geometries[i] = GetCachedGeometry(products[i].Key, products[i].Value, options);
                    reportOneDone();
                }

                return geometries;
            }

            // The products do not depend on one another, so those of a file held in memory are converted on every core
            // at once and gathered back in order. Each is converted under the tolerance in force here, a scope the
            // caller opened included, which the other threads would not see otherwise. A product that fails fails the
            // call as it would one at a time: the first to fail in order is the one thrown.
            Tolerance tolerance = Tolerance.Global;
            var failures = new Exception[products.Length];

            Parallel.For(0, products.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
            {
                try
                {
                    using (Tolerance.Use(tolerance))
                    {
                        geometries[i] = GetCachedGeometry(products[i].Key, products[i].Value, options);
                    }
                }
                catch (Exception exception)
                {
                    failures[i] = exception;
                }

                reportOneDone();
            });

            Exception first = failures.FirstOrDefault(failure => failure != null);
            if (first != null)
            {
                ExceptionDispatchInfo.Capture(first).Throw();
            }

            return geometries;
        }

        /// <summary>
        /// Returns what to call as each product is done: it counts them and reports every hundredth of the total (and the
        /// last), one report at a time and with the count only growing, from whichever thread finishes the product.
        /// </summary>
        private Action ProductsDoneReporter(int total, IProgress<IfcConvertProgress> progress)
        {
            if (progress == null)
            {
                return () => { };
            }

            if (total == 0)
            {
                progress.Report(new IfcConvertProgress(IfcConvertPhase.Converting, _filePath, 0, 0));
                return () => { };
            }

            int step = Math.Max(1, total / 100);
            int done = 0;
            int reported = 0;
            object gate = new object();

            return () =>
            {
                int count = Interlocked.Increment(ref done);
                if (count % step == 0 || count == total)
                {
                    lock (gate)
                    {
                        if (count > reported)
                        {
                            reported = count;
                            progress.Report(
                                new IfcConvertProgress(IfcConvertPhase.Converting, _filePath, count, total)
                            );
                        }
                    }
                }
            };
        }

        public IEnumerable<IfcProductGeometry> EnumerateGeometries(IfcConvertOptions options)
        {
            foreach (KeyValuePair<string, IIfcProduct> kv in ModelWideProducts(options))
            {
                yield return GetCachedGeometry(kv.Key, kv.Value, options);
            }
        }

        public IEnumerable<GeoSolid3> EnumerateSolids(IfcConvertOptions options)
        {
            foreach (KeyValuePair<string, IIfcProduct> kv in ModelWideProducts(options))
            {
                foreach (GeoSolid3 solid in GetCachedGeometry(kv.Key, kv.Value, options).Solids)
                {
                    yield return solid;
                }
            }
        }

        public IReadOnlyList<IfcProductMetadata> GetProductCatalog()
        {
            List<IfcProductMetadata> catalog = new List<IfcProductMetadata>(_productsByGuid.Count);
            foreach (IIfcProduct product in _productsByGuid.Values)
            {
                catalog.Add(ToMetadata(product));
            }

            return catalog;
        }

        public IReadOnlyList<IfcProductMetadata> GetProductMetadata(IEnumerable<string> guids)
        {
            // _productsByGuid is the index by GlobalId already, so each id is one lookup, not a pass over the catalog.
            List<IfcProductMetadata> metadata = new List<IfcProductMetadata>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string guid in guids)
            {
                if (
                    !string.IsNullOrWhiteSpace(guid)
                    && seen.Add(guid)
                    && _productsByGuid.TryGetValue(guid, out IIfcProduct product)
                )
                {
                    metadata.Add(ToMetadata(product));
                }
            }

            return metadata;
        }

        private static IfcProductMetadata ToMetadata(IIfcProduct product)
        {
            string typeName = IfcTypeNames.GetName(product);
            string tag = (product as IIfcElement)?.Tag?.ToString() ?? string.Empty;
            return new IfcProductMetadata(
                product.GlobalId.ToString(),
                product.Name?.ToString() ?? string.Empty,
                typeName,
                tag
            );
        }

        public IReadOnlyList<IfcProductMaterial> GetMaterials(string guid)
        {
            return _productsByGuid.TryGetValue(guid ?? string.Empty, out IIfcProduct product)
                ? MaterialReader.Read(product)
                : Array.Empty<IfcProductMaterial>();
        }

        public IReadOnlyDictionary<string, IfcPropertySet> GetProperties(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return EmptyPropertySets;
            }

            if (!_productsByGuid.TryGetValue(guid, out IIfcProduct product))
            {
                return EmptyPropertySets;
            }

            return _propertyCache
                .GetOrAdd(guid, _ => new Lazy<IReadOnlyDictionary<string, IfcPropertySet>>(() =>
                    _propertyReader.Value.Read(product)
                ))
                .Value;
        }

        private static readonly IReadOnlyDictionary<string, IfcPropertySet> EmptyPropertySets = new Dictionary<
            string,
            IfcPropertySet
        >(StringComparer.OrdinalIgnoreCase);

        internal IIfcProduct GetProduct(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return null;
            }

            _productsByGuid.TryGetValue(guid, out IIfcProduct product);
            return product;
        }

        internal IEnumerable<T> GetProducts<T>()
            where T : IIfcProduct
        {
            return _productsByGuid.Values.OfType<T>();
        }

        private static bool MatchesIfcType(IIfcProduct product, string typeName)
        {
            return IfcTypeNames.IsOfType(product, typeName);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _store?.Dispose();
        }
    }
}
