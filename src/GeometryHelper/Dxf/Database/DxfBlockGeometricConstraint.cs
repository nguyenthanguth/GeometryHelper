using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A geometric constraint of a dynamic block as it holds it, one of <see cref="DxfBlockTableRecord.GeometricConstraints"/>:
    /// its kind and what it is put on.
    /// </summary>
    /// <remarks>What it holds is read once: changing the block afterwards does not change it.</remarks>
    public sealed class DxfBlockGeometricConstraint
    {
        internal DxfBlockGeometricConstraint(
            DxfBlockTableRecord block,
            int node,
            DxfGeometricConstraintType type,
            IReadOnlyList<DxfConstraintReference> on
        )
        {
            Block = block;
            Node = node;
            Type = type;
            On = on;
        }

        /// <summary>The block the constraint is of.</summary>
        internal DxfBlockTableRecord Block { get; }

        /// <summary>The id of the constraint's node in the block's constraint group.</summary>
        internal int Node { get; }

        /// <summary>Gets the kind of the constraint.</summary>
        public DxfGeometricConstraintType Type { get; }

        /// <summary>
        /// Gets what the constraint is put on, as <see cref="DxfBlockTableRecord.AddGeometricConstraint"/> takes it: one point
        /// or line of a horizontal, a vertical and a fix, two of the others.
        /// </summary>
        public IReadOnlyList<DxfConstraintReference> On { get; }
    }
}
