using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.IfcConvert.Models;
using Xbim.Ifc4.Interfaces;

namespace GeometryHelper.IfcConvert.Core.Internal
{
    /// <summary>
    /// Reads the materials a product is associated with (<c>IfcRelAssociatesMaterial</c>) into xBIM-free models.
    /// <para>
    /// A material association of the product itself is taken as it stands. Only when the product has none, the material
    /// of its type (<c>IfcRelDefinesByType</c>) applies, as IFC specifies.
    /// </para>
    /// </summary>
    internal static class MaterialReader
    {
        public static IReadOnlyList<IfcProductMaterial> Read(IIfcProduct product)
        {
            if (product == null)
            {
                return Array.Empty<IfcProductMaterial>();
            }

            List<IfcProductMaterial> materials = ReadAssociations(product);
            if (materials.Count > 0)
            {
                return materials;
            }

            foreach (IIfcRelDefinesByType typeRel in product.IsTypedBy ?? Enumerable.Empty<IIfcRelDefinesByType>())
            {
                if (typeRel?.RelatingType != null)
                {
                    materials = ReadAssociations(typeRel.RelatingType);
                    if (materials.Count > 0)
                    {
                        return materials;
                    }
                }
            }

            return Array.Empty<IfcProductMaterial>();
        }

        private static List<IfcProductMaterial> ReadAssociations(IIfcObjectDefinition definition)
        {
            List<IfcProductMaterial> materials = new List<IfcProductMaterial>();
            foreach (IIfcRelAssociatesMaterial rel in definition.HasAssociations.OfType<IIfcRelAssociatesMaterial>())
            {
                materials.AddRange(Expand(rel.RelatingMaterial));
            }

            return materials;
        }

        // A plain material, a list, or a layer, profile or constituent set (or the usage that points at one).
        private static IEnumerable<IfcProductMaterial> Expand(IIfcMaterialSelect select)
        {
            switch (select)
            {
                case IIfcMaterial material:
                    yield return Make(material, null, null, null);
                    break;

                case IIfcMaterialList list:
                    foreach (IIfcMaterial item in list.Materials)
                    {
                        yield return Make(item, null, null, null);
                    }

                    break;

                case IIfcMaterialLayerSetUsage layerUsage:
                    foreach (IfcProductMaterial item in Expand(layerUsage.ForLayerSet))
                    {
                        yield return item;
                    }

                    break;

                case IIfcMaterialLayerSet layerSet:
                    foreach (IIfcMaterialLayer layer in layerSet.MaterialLayers)
                    {
                        if (layer.Material != null)
                        {
                            yield return Make(layer.Material, layerSet.LayerSetName, layer.Name, null);
                        }
                    }

                    break;

                case IIfcMaterialProfileSetUsage profileUsage:
                    foreach (IfcProductMaterial item in Expand(profileUsage.ForProfileSet))
                    {
                        yield return item;
                    }

                    break;

                case IIfcMaterialProfileSet profileSet:
                    foreach (IIfcMaterialProfile profile in profileSet.MaterialProfiles)
                    {
                        if (profile.Material != null)
                        {
                            yield return Make(
                                profile.Material,
                                profileSet.Name,
                                profile.Name,
                                profile.Profile?.ProfileName
                            );
                        }
                    }

                    break;

                case IIfcMaterialConstituentSet constituentSet:
                    foreach (IIfcMaterialConstituent constituent in constituentSet.MaterialConstituents)
                    {
                        if (constituent.Material != null)
                        {
                            yield return Make(constituent.Material, constituentSet.Name, constituent.Name, null);
                        }
                    }

                    break;
            }
        }

        private static IfcProductMaterial Make(
            IIfcMaterial material,
            string setName,
            string partName,
            string profileName
        )
        {
            return new IfcProductMaterial(
                material.Name.ToString(),
                material.Category?.ToString(),
                setName,
                partName,
                profileName
            );
        }
    }
}
