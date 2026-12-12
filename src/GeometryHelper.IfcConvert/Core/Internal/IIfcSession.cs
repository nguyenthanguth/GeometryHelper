using System;
using System.Collections.Generic;
using System.Threading;
using GeometryHelper.Geometry;
using GeometryHelper.IfcConvert.Models;

namespace GeometryHelper.IfcConvert.Core.Internal
{
    /// <summary>
    /// Pure GeometryHelper session interface separating high-level APIs from xBIM types.
    /// </summary>
    internal interface IIfcSession : IDisposable
    {
        int ProductCount { get; }
        string SchemaVersion { get; }
        string OriginalLengthUnit { get; }
        IReadOnlyList<string> DuplicateGlobalIds { get; }

        /// <summary>
        /// Gets whether the file was read whole into memory rather than kept in a database on disk.
        /// </summary>
        bool IsInMemory { get; }

        IfcConvertOptions ResolveUnitOptions(IfcConvertOptions options);

        GeoSolid3 GetSolid(string guid, IfcConvertOptions options);
        IReadOnlyList<GeoSolid3> GetSolids(string guid, IfcConvertOptions options);
        IfcProductGeometry GetGeometry(string guid, IfcConvertOptions options);
        IReadOnlyList<GeoSphere3> GetSpheres(string guid, IfcConvertOptions options);
        IReadOnlyList<GeoSpline3> GetSplines(string guid, IfcConvertOptions options);

        IReadOnlyList<GeoSolid3> GetSolidsByType(string ifcTypeName, IfcConvertOptions options);
        IReadOnlyList<IfcProductGeometry> GetGeometriesByType(string ifcTypeName, IfcConvertOptions options);

        IReadOnlyList<GeoSolid3> GetAllSolids(IfcConvertOptions options);
        IReadOnlyList<IfcProductGeometry> GetAllGeometries(
            IfcConvertOptions options,
            IProgress<IfcConvertProgress> progress,
            CancellationToken cancellationToken
        );
        IEnumerable<IfcProductGeometry> EnumerateGeometries(IfcConvertOptions options);
        IEnumerable<GeoSolid3> EnumerateSolids(IfcConvertOptions options);

        IReadOnlyList<IfcProductMetadata> GetProductCatalog();
        IReadOnlyList<IfcProductMetadata> GetProductMetadata(IEnumerable<string> guids);
        IReadOnlyList<IfcProductMaterial> GetMaterials(string guid);

        IReadOnlyDictionary<string, IfcPropertySet> GetProperties(string guid);
    }
}
