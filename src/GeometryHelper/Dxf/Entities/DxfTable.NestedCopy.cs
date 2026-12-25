using System;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    // A copy of a table taken out of a block, as AutoCAD's NCOPY places it.
    public sealed partial class DxfTable
    {
        /// <summary>
        /// Places a table as AutoCAD 2021's <c>NCOPY</c> places the one it takes out of a block reference placed by
        /// <paramref name="placing"/>: moved and turned with it, its columns scaled by the scale along its rows, its rows and
        /// text heights by the scale down them, and its cell margins left as they are; a mirrored placing turns it, its words
        /// not mirrored. A table of columns 30, rows 10 and margins 1 placed by scales 2 along x and 3 along y has columns 60,
        /// rows 30 and margins 1. Its block is drawn anew where it is scaled, the rows its cells have no room in raised.
        /// </summary>
        /// <param name="placing">The transformation of the reference, or of the references one in another, that shows it.</param>
        /// <exception cref="ArgumentException">Thrown when the transformation does not keep the table's rows and columns at right angles.</exception>
        internal void PlaceAsNestedCopy(GeoTransform3 placing)
        {
            CheckEditable();
            GeoPoint3 position = Position;
            GeoVector3 normal = Normal;
            GeoVector3 along = Direction.Divide(Direction.Length);
            GeoVector3 across = normal.CrossProduct(along);
            GeoPoint3 origin = placing.Transform(position);
            GeoVector3 x = placing.Transform(position + along) - origin;
            GeoVector3 y = placing.Transform(position + across) - origin;
            double wide = x.Length;
            double high = y.Length;
            double tolerance = Tolerance.Default.EqualVector;

            if (
                !(wide > 0.0 && high > 0.0)
                || Math.Abs(x.DotProduct(y)) > tolerance * wide * high
                || double.IsInfinity(wide + high)
            )
            {
                throw new ArgumentException(
                    "A table is placed by a transformation that keeps its rows and columns at right angles only.",
                    nameof(placing)
                );
            }

            // The normal the placing gives the plane, on the side it gives the table's normal: a mirrored table is turned.
            GeoVector3 up = x.CrossProduct(y);
            up = up.Divide(up.Length);
            up = up.DotProduct(placing.Transform(position + normal) - origin) < 0.0 ? up.Multiply(-1.0) : up;
            x = x.Divide(wide);
            GeoVector3[] from = { along, across, normal };
            GeoVector3[] to = { x, up.CrossProduct(x), up };
            var turn = new double[4, 4];

            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        turn[i, j] += high * Part(to[k], i) * Part(from[k], j);
                    }
                }
            }

            for (int i = 0; i < 3; i++)
            {
                turn[i, 3] = Part(origin.ToVector(), i);

                for (int j = 0; j < 3; j++)
                {
                    turn[i, 3] -= turn[i, j] * Part(position.ToVector(), j);
                }
            }

            turn[3, 3] = 1.0;
            _marginsKept = true;

            try
            {
                TransformBy(new GeoTransform3(turn));
            }
            finally
            {
                _marginsKept = false;
            }

            bool unlike = Math.Abs(wide - high) > 1e-9 * high;

            for (int column = 0; unlike && column < NumColumns; column++)
            {
                SetColumnWidth(column, ColumnWidth(column) * (wide / high));
            }

            if (IsResident && (unlike || Math.Abs(high - 1.0) > 1e-9))
            {
                RecomputeTableBlock();
            }

            double Part(GeoVector3 v, int i) =>
                i == 0 ? v.X
                : i == 1 ? v.Y
                : v.Z;
        }
    }
}
