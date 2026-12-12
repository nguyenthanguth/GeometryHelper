namespace GeometryHelper.IfcConvert.Models
{
    /// <summary>
    /// One material of an IFC product, with the layer set, profile set or constituent set it comes from when the product
    /// has one. Does not expose any xBIM types.
    /// </summary>
    /// <remarks>
    /// A product with a plain <c>IfcMaterial</c> gives one of these, with <see cref="SetName"/>, <see cref="PartName"/>
    /// and <see cref="ProfileName"/> empty. A beam whose <c>IfcMaterialProfileSet</c> 'HEA200' holds one profile 'HEA 200'
    /// of material 'S355' gives <c>Name</c> 'S355', <c>SetName</c> 'HEA200' and <c>ProfileName</c> 'HEA 200'; a wall of
    /// three layers gives three, one for each layer that has a material.
    /// </remarks>
    public sealed class IfcProductMaterial
    {
        /// <summary>Gets the name of the material (<c>IfcMaterial.Name</c>). Empty if the file gives none.</summary>
        public string Name { get; }

        /// <summary>Gets the category of the material (<c>IfcMaterial.Category</c>, IFC4 and later, such as "Steel"). Empty if none.</summary>
        public string Category { get; }

        /// <summary>
        /// Gets the name of the set the material belongs to: the layer set, the profile set or the constituent set.
        /// Empty for a plain material or one of an <c>IfcMaterialList</c>, and for a set the file gives no name.
        /// </summary>
        public string SetName { get; }

        /// <summary>
        /// Gets the name of the layer, profile or constituent the material is that of, within its set. Empty for a
        /// plain material, and for a part the file gives no name (the layers of IFC2X3 have none).
        /// </summary>
        public string PartName { get; }

        /// <summary>
        /// Gets the name of the profile (<c>IfcProfileDef.ProfileName</c>) of an <c>IfcMaterialProfile</c>, such as
        /// "HEA 200". Empty for anything that is not a profile of a profile set, and for a profile with no name.
        /// </summary>
        public string ProfileName { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="IfcProductMaterial"/>.
        /// </summary>
        /// <param name="name">The name of the material.</param>
        /// <param name="category">The category of the material (optional).</param>
        /// <param name="setName">The name of the layer set, profile set or constituent set (optional).</param>
        /// <param name="partName">The name of the layer, profile or constituent (optional).</param>
        /// <param name="profileName">The name of the profile of a profile set (optional).</param>
        public IfcProductMaterial(
            string name,
            string category = null,
            string setName = null,
            string partName = null,
            string profileName = null
        )
        {
            Name = name ?? string.Empty;
            Category = category ?? string.Empty;
            SetName = setName ?? string.Empty;
            PartName = partName ?? string.Empty;
            ProfileName = profileName ?? string.Empty;
        }

        /// <inheritdoc />
        public override string ToString()
        {
            string profile = string.IsNullOrEmpty(ProfileName) ? string.Empty : " (profile " + ProfileName + ")";
            return Name + profile;
        }
    }
}
