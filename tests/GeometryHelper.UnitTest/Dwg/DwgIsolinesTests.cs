using System.IO;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>ISOLINES of a DWG's header.</summary>
    public class DwgIsolinesTests
    {
        private static DxfDatabase Reopened(DxfDatabase db)
        {
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");
            return DwgReader.Open(new MemoryStream(stream.ToArray(), false));
        }

        [Fact]
        public void IsolinesSet_AreKeptThroughADwg()
        {
            var db = new DxfDatabase("AC1032") { Isolines = 12 };

            Assert.Equal(12, Reopened(db).Isolines);
            // A DXF keeps them in the drawing's variables, a DWG read again in its header.
            Assert.Equal(12, DxfDatabase.Parse(db.ToText()).Isolines);
        }

        [Fact]
        public void TheHeaderOfADwg_WinsOverAVariableOfItsObjects()
        {
            var db = new DxfDatabase("AC1032") { Isolines = 12 };
            DxfDatabase read = Reopened(db);
            Assert.NotNull(read.File.DwgIsolines);
            read.File.DwgIsolines = 6;

            Assert.Equal(6, read.Isolines);
            Assert.Equal(6, Reopened(read).Isolines);
        }
    }
}
