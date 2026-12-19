using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Core
{
    /// <summary>
    /// The separate lumps of a surface mesh: one point of each, to ask where it stands against another body.
    /// </summary>
    /// <remarks>
    /// A body is not always one piece: a beam cut in two by a through opening is two lumps, and a lump standing wholly
    /// inside another body, touching nothing of it, is in it, which the other lump of the first body says nothing about.
    /// Triangles that share a corner exactly are one lump, so two pieces that touch at one exactly shared corner or edge
    /// are one lump here. Corners a hair apart do not join, so a lump may come in more than one piece, and each piece is one
    /// more point asked, not a wrong answer. A point of a piece is as good as any: where surfaces do not touch, a piece
    /// stands wholly inside another body or wholly outside it.
    /// </remarks>
    internal static class MeshLumps
    {
        /// <summary>
        /// Gets one corner of each lump of a mesh, in the order of the first triangle of each.
        /// </summary>
        /// <param name="mesh">The triangles of a surface.</param>
        /// <returns>The first of them is the first corner of the first triangle; none for an empty mesh.</returns>
        internal static GeoPoint3[] Points(GeoTriangle3[] mesh)
        {
            int count = mesh.Length;
            var parent = new int[count];
            var seen = new Dictionary<Corner, int>(count * 2);

            for (int i = 0; i < count; i++)
            {
                parent[i] = i;
            }

            for (int i = 0; i < count; i++)
            {
                Join(seen, parent, new Corner(mesh[i].A), i);
                Join(seen, parent, new Corner(mesh[i].B), i);
                Join(seen, parent, new Corner(mesh[i].C), i);
            }

            var points = new List<GeoPoint3>();

            for (int i = 0; i < count; i++)
            {
                if (Root(parent, i) == i)
                {
                    points.Add(mesh[i].A);
                }
            }

            return points.ToArray();
        }

        private static void Join(Dictionary<Corner, int> seen, int[] parent, Corner corner, int triangle)
        {
            if (!seen.TryGetValue(corner, out int other))
            {
                seen[corner] = triangle;
                return;
            }

            int a = Root(parent, triangle);
            int b = Root(parent, other);

            if (a != b)
            {
                // The lower triangle is the root, so the lump is shown by its first triangle.
                parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        private static int Root(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        /// <summary>
        /// A corner by its coordinates as they are stored: two corners are one when they are the same numbers.
        /// </summary>
        private readonly struct Corner : IEquatable<Corner>
        {
            private readonly long _x,
                _y,
                _z;

            internal Corner(GeoPoint3 point)
            {
                _x = BitConverter.DoubleToInt64Bits(point.X);
                _y = BitConverter.DoubleToInt64Bits(point.Y);
                _z = BitConverter.DoubleToInt64Bits(point.Z);
            }

            public bool Equals(Corner other) => _x == other._x && _y == other._y && _z == other._z;

            public override bool Equals(object obj) => obj is Corner other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    long hash = _x * 73856093L ^ _y * 19349663L ^ _z * 83492791L;
                    return (int)(hash ^ (hash >> 32));
                }
            }
        }
    }
}
