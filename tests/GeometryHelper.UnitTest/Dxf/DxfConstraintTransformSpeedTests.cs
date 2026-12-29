using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Many objects of one constraint group moved one after the other: the group is read once and written once, where each
    /// move read and wrote the whole of it (640 entities took 12 s).
    /// </summary>
    public class DxfConstraintTransformSpeedTests
    {
        [Fact]
        public void EightHundredConstrainedEntitiesAreMovedInNoTime()
        {
            DxfDatabase source = Sample();
            var drawing = new DxfDatabase("AC1032");

            for (int i = 0; i < 80; i++)
            {
                GeoTransform3 aside = GeoTransform3.Translation(new GeoVector3(1000 * i, 0, 0));
                var made = source.CloneWithConstraints(
                    source.ModelSpace.ToList(),
                    drawing.ModelSpace,
                    aside,
                    out var brought
                );

                foreach (DxfEntity entity in made.Concat(brought).Where(e => e.Handle != null).ToList())
                {
                    entity.TransformBy(aside);
                }
            }

            GeoTransform3 move = GeoTransform3.Translation(new GeoVector3(7, 12, 0));
            var all = drawing.ModelSpace.ToList();
            var watch = Stopwatch.StartNew();

            foreach (DxfEntity entity in all)
            {
                entity.TransformBy(move);
            }

            drawing.ToText();

            Assert.Equal(800, all.Count);
            Assert.True(watch.ElapsedMilliseconds < 5000, watch.ElapsedMilliseconds + " ms");
        }

        private static DxfDatabase Sample()
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintTransformSpeedTests).Assembly;
            string name = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.moved-parts-base-2018.dxf.gz"));

            using (Stream packed = assembly.GetManifestResourceStream(name))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }
    }
}
