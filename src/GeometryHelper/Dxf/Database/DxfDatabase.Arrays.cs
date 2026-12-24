using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Keeps each associative array among entities the caller has just transformed as AutoCAD 2021's MOVE, ROTATE, SCALE,
        /// MIRROR and ALIGN keep it (measured on rectangular and polar arrays and on arrays along lines, arcs, circles,
        /// ellipses, polylines and splines). Call it once, after every entity has had
        /// <see cref="DxfEntity.TransformBy(GeoTransform3)"/>, the arrays' INSERTs and their paths among them.
        /// Entities that are no associative array are passed over, and an array given twice is transformed once.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A move, turn or mirroring is kept by the INSERT and by the body of the array. A scaling is not: the spacings, the
        /// radius, the start offset and the source objects are scaled instead and the INSERT stays unscaled, so that a
        /// rectangular array of columns 15 apart scaled by 2 has columns 30 apart, its items twice the size. An item replaced
        /// by another object moves with its place and keeps its size; an item moved by itself stays as far from its place as
        /// it was. A spacing given by an expression is scaled, and the expression becomes the number.
        /// </para>
        /// <para>
        /// A path array transformed with its path stays tied to it; one transformed without it keeps the curve itself and no
        /// path. A path given without its array changes nothing here: the array stays tied to it, its items stand where they
        /// stood, and AutoCAD lays them along the path when the array or the path is next changed.
        /// </para>
        /// <para>
        /// To undo it, put back the records of before. The inverse transformation given after it brings the geometry back,
        /// but neither the tie to a path left behind nor an expression.
        /// </para>
        /// </remarks>
        /// <param name="entities">The entities transformed, or the copies transformed, each array and each path among them.</param>
        /// <param name="transform">The transformation they were given.</param>
        /// <returns>
        /// The INSERTs of the arrays kept, in the order given: what follows an edit of an array need not look at them again.
        /// An array is not among them where the transformation is not one AutoCAD 2021 gives an array (a scaling uneven
        /// across the axes, a shear), where it is scaled and the block of its items or of its source objects is drawn by
        /// another INSERT too, where a source object cannot be scaled, and where its records are not the ones read here. Such
        /// an array is drawn as <see cref="DxfEntity.TransformBy(GeoTransform3)"/> left it, but its records are those of
        /// before: AutoCAD draws it by them again, in its old place or size, at the next change of the array or of its path.
        /// The caller explodes it or makes it anew where that matters. The other arrays given are kept all the same.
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
