using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An angle of two lines set by <c>SetDimensionalConstraint</c> and then converted: the DIMENSION still stands at the old
    /// angle, and the parameter is taken from the lines as they are.
    /// </summary>
    public class DxfDynamicBlockSetThenConvertTests
    {
        private static DxfDatabase Fixture(string name = "dimensional")
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockSetThenConvertTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints." + name + ".dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        // Block B3 of the fixture: ang1 between a line along x and one rising to (60, 30).
        [Theory]
        [InlineData(40)]
        [InlineData(90)]
        [InlineData(150)]
        [InlineData(153.434948822922)] // 180 less the angle drawn, which the DIMENSION's old lines make too.
        public void AnAngleSet_IsStillConverted(double degrees)
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable["B3"];
            string value = degrees.ToString(System.Globalization.CultureInfo.InvariantCulture);
            block.SetDimensionalConstraint("ang1", "ang1", string.Empty, value);
            double radians = degrees * Math.PI / 180.0;
            var end = new GeoPoint3(Math.Cos(radians), Math.Sin(radians), 0.0);

            DxfBlockConstraintParameter angle = block.ConvertDimensionalConstraint("ang1");

            Assert.Equal(0.0, angle.Vertex.Value.X, 6);
            Assert.Equal(0.0, angle.Vertex.Value.Y, 6);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfDynamicBlockReferenceProperty property = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "ang1"
            );
            Assert.Equal(radians, (double)property.Value, 9);

            // Set back to the angle drawn, the line along x stays and the other turns.
            property.Value = Math.Atan2(30, 60);
            List<DxfLine> lines = db.BlockTable[insert.Name].OfType<DxfLine>().ToList();
            Assert.Contains(lines, line => line.EndPoint.IsEqualTo(new GeoPoint3(80, 0, 0), new Tolerance(1E-6, 1E-6)));
            Assert.Contains(lines, line =>
                Math.Abs(Math.Atan2(line.EndPoint.Y, line.EndPoint.X) - Math.Atan2(30, 60)) < 1E-9
            );
        }
    }
}
