using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Keeps each associative array among entities the caller has just transformed as AutoCAD 2021's MOVE, ROTATE, SCALE,
        /// MIRROR and ALIGN keep it (measured on a rectangular, a polar and path arrays). Call it once, after every entity
        /// has had <see cref="DxfEntity.TransformBy(GeoTransform3)"/>, the arrays' INSERTs and their paths among them.
        /// A move, turn or mirroring is kept by the INSERT and by the body of the array. A scaling is not: the spacings, the
        /// radius and the source objects are scaled instead and the INSERT stays unscaled, so that a rectangular array of
        /// columns 15 apart scaled by 2 has columns 30 apart, its items twice the size (an item replaced by another object
        /// moves with its place and keeps its size). A path array transformed with its path stays tied to it; one transformed
        /// without it keeps the curve itself and no path. Entities that are no associative array are passed over.
        /// </summary>
        /// <param name="entities">The entities transformed, or the copies transformed, each array and each path among them.</param>
        /// <param name="transform">The transformation they were given.</param>
        /// <returns>
        /// The INSERTs of the arrays kept, in the order given: what follows an edit of an array need not look at them again.
        /// An array is not among them, and nothing of it is changed, where the transformation is not one AutoCAD 2021 gives an
        /// array (a scaling uneven across the axes, a shear), where the INSERT that draws its items or the block of its source
        /// objects is drawn by another INSERT too, and where its records are not the ones read here.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="entities"/> or <paramref name="transform"/> is null.</exception>
        public IReadOnlyList<DxfBlockReference> TransformAssociativeArrays(
            IReadOnlyList<DxfEntity> entities,
            GeoTransform3 transform
        )
        {
            if (entities == null)
            {
                throw new ArgumentNullException(nameof(entities));
            }

            if (transform == null)
            {
                throw new ArgumentNullException(nameof(transform));
            }

            return File.TransformArrays(entities, transform);
        }
    }
}
