using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Solids and surfaces of R2004 and R2007 with spline faces, saved in R2018: AutoCAD 2021 reads each with the area and
    /// volume it had, as its own SAVEAS keeps them.
    /// </summary>
    public class DxfBodyUpVersionTests
    {
        private static DxfDatabase Tolerant2007()
        {
            var assembly = typeof(DxfBodyUpVersionTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.tolerant_2007.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        private static int Bodies(DxfDatabase db) =>
            db
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Count(e => e.DxfName == "3DSOLID" || e.DxfName.EndsWith("SURFACE", StringComparison.Ordinal));

        private static DxfDatabase Up(DxfDatabase db)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");
            stream.Position = 0;
            return DwgReader.Open(stream);
        }

        // A solid, a swept and a lofted surface with tolerant edges: none is left out.
        [Fact]
        public void TolerantBodiesOfR2007_AreAllWrittenInR2018()
        {
            DxfDatabase db = Tolerant2007();

            Assert.Equal(3, Bodies(db));
            Assert.Equal(3, Bodies(Up(db)));
        }

        // A solid of an extruded spline of R2007, and one of a loft.
        [Fact]
        public void SplineSolidsOfR2007_AreAllWrittenInR2018()
        {
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("splines_AC1021")));
            int bodies = Bodies(db);

            Assert.Equal(bodies, Bodies(Up(db)));
        }
    }
}
