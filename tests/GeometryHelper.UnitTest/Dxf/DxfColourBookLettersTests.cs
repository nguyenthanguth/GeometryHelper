using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A colour book's name of letters beyond ASCII is read back as written, from the formats before Unicode.</summary>
    public class DxfColourBookLettersTests
    {
        private const string Name = "Sơn$Đỏ 7";
        private const string Escaped = @"S\U+01A1n$\U+0110\U+1ECF 7";

        // A line of a true colour of a book, its name as AutoCAD writes it before R2007: each letter beyond ASCII its escape.
        private static DxfDatabase Drawn(string version)
        {
            var db = new DxfDatabase(version);
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)) { Color = DxfColor.FromRgb(1, 2, 3) }
            );
            string text = Regex.Replace(db.ToText(), @"(\n *420\r?\n *66051)(\r?\n)", "$1${2}430${2}" + Escaped + "$2");
            return DxfDatabase.Parse(text);
        }

        private static string ColourName(DxfDatabase db) => db.ModelSpace.OfType<DxfLine>().Single().Color.ColorName;

        [Fact]
        public void FromAnR2004Dxf() => Assert.Equal(Name, ColourName(Drawn("AC1018")));

        [Fact]
        public void FromAnR2000Dwg()
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(Drawn("AC1018"), stream, "AC1015");
                stream.Position = 0;
                Assert.Equal(Name, ColourName(DwgReader.Open(stream)));
            }
        }
    }
}
