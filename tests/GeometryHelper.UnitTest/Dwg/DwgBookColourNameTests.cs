using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>The name of a colour of a book in a DWG of a drawing that holds no DBCOLOR of it.</summary>
    public class DwgBookColourNameTests
    {
        private const string Name = "PANTONE$Red 032 C";

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void ABookColourOfNoObject_KeepsItsNameInADwg(string version)
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < 2; i++)
            {
                var line = new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(10, i, 0));
                db.ModelSpace.AppendEntity(line);
                line.TrueColor = 0xED2939;
                line.Item.File.SetCommon(line.Item, 430, Name);
            }

            string before = db.ToText();
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            Assert.Equal(before, db.ToText());
            stream.Position = 0;
            DxfDatabase read = DwgReader.Open(stream);

            foreach (DxfLine line in read.ModelSpace.OfType<DxfLine>())
            {
                Assert.Equal(Name, line.Color.ColorName);
                Assert.Equal(0xED2939, line.TrueColor);
            }

            Assert.Equal(2, read.ModelSpace.OfType<DxfLine>().Count());
        }
    }
}
