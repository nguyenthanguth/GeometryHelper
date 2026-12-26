using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GeometryHelper.Geometry;

namespace GeometryHelper.Export
{
    /// <summary>
    /// Writes triangles as an STL file, binary or text, for 3D printing and viewers that read STL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Coordinates are written as given: AutoCAD's STLOUT first moves a solid that reaches below zero up to the positive side,
    /// which a caller that wants its files can do before adding the triangles. Each triangle gets the unit normal of its
    /// corners, counter-clockwise from outside. Text writes each number exactly; binary writes single precision, as the
    /// format keeps it, so that a coordinate of 100 000 is kept to about 0.008.
    /// </para>
    /// <code>
    /// new StlWriter().Add(solid.GetTriangles(0.01, Tolerance.Default)).Save("part.stl", true);
    /// </code>
    /// </remarks>
    public sealed class StlWriter
    {
        private readonly List<GeoTriangle3> _triangles = new List<GeoTriangle3>();

        /// <summary>Gets how many triangles the writer holds.</summary>
        public int Count => _triangles.Count;

        /// <summary>Adds triangles.</summary>
        /// <param name="triangles">The triangles, counter-clockwise from outside.</param>
        /// <returns>This writer, for adding the next shape.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the sequence is null.</exception>
        public StlWriter Add(IEnumerable<GeoTriangle3> triangles)
        {
            if (triangles == null)
            {
                throw new ArgumentNullException(nameof(triangles));
            }

            _triangles.AddRange(triangles);
            return this;
        }

        /// <summary>Gets the file as text, <c>solid GeometryHelper</c> to <c>endsolid</c>.</summary>
        public override string ToString()
        {
            var text = new StringBuilder("solid GeometryHelper\n");

            foreach (GeoTriangle3 triangle in _triangles)
            {
                GeoVector3 normal = NormalOf(triangle);
                text.Append(" facet normal ");
                Write(text, normal.X, normal.Y, normal.Z);
                text.Append("  outer loop\n");

                foreach (GeoPoint3 corner in new[] { triangle.A, triangle.B, triangle.C })
                {
                    text.Append("   vertex ");
                    Write(text, corner.X, corner.Y, corner.Z);
                }

                text.Append("  endloop\n endfacet\n");
            }

            return text.Append("endsolid GeometryHelper\n").ToString();
        }

        /// <summary>Gets the bytes of the file: an 80-byte header, the count, and 50 bytes a triangle.</summary>
        public byte[] ToBytes()
        {
            var bytes = new MemoryStream(84 + 50 * _triangles.Count);

            using (var writer = new BinaryWriter(bytes))
            {
                var header = new byte[80];
                Encoding.ASCII.GetBytes("GeometryHelper").CopyTo(header, 0);
                writer.Write(header);
                writer.Write((uint)_triangles.Count);

                foreach (GeoTriangle3 triangle in _triangles)
                {
                    GeoVector3 normal = NormalOf(triangle);

                    foreach (double value in new[] { normal.X, normal.Y, normal.Z })
                    {
                        writer.Write((float)value);
                    }

                    foreach (GeoPoint3 corner in new[] { triangle.A, triangle.B, triangle.C })
                    {
                        writer.Write((float)corner.X);
                        writer.Write((float)corner.Y);
                        writer.Write((float)corner.Z);
                    }

                    writer.Write((ushort)0);
                }
            }

            return bytes.ToArray();
        }

        /// <summary>Writes the file.</summary>
        /// <param name="path">Where to write.</param>
        /// <param name="binary">Whether to write it in binary rather than text.</param>
        public void Save(string path, bool binary)
        {
            if (binary)
            {
                File.WriteAllBytes(path, ToBytes());
            }
            else
            {
                File.WriteAllText(path, ToString(), new UTF8Encoding(false));
            }
        }

        private static GeoVector3 NormalOf(GeoTriangle3 triangle)
        {
            GeoVector3 across = triangle.A.GetVectorTo(triangle.B).CrossProduct(triangle.A.GetVectorTo(triangle.C));
            double length = across.Length;
            return length > 0.0 ? across.Divide(length) : across;
        }

        private static void Write(StringBuilder text, double x, double y, double z) =>
            text.Append(Numbers.Exact(x))
                .Append(' ')
                .Append(Numbers.Exact(y))
                .Append(' ')
                .Append(Numbers.Exact(z))
                .Append('\n');
    }
}
