using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A dependency on geometry of R2013 or later names the class of its edge by a number: one of another name is left out, not
    /// written as the number of another class.
    /// </summary>
    public class DwgUnknownEdgeNameTests
    {
        private static string Text(string edge)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            string text = db.ToText().Replace("\r\n", "\n");
            int root = text.IndexOf("  0\nDICTIONARY\n  5\n", System.StringComparison.Ordinal);
            int from = text.IndexOf("  5\n", root, System.StringComparison.Ordinal) + 4;
            string dictionary = text.Substring(from, text.IndexOf('\n', from) - from);
            string record =
                "  0\nACDBASSOCGEOMDEPENDENCY\n  5\nF201\n330\n"
                + dictionary
                + "\n100\nAcDbAssocDependency\n 90\n2\n 90\n0\n290\n1\n290\n0\n290\n1\n290\n1\n 90\n0\n330\n0\n290\n0\n330\n0\n"
                + "330\n0\n360\n0\n 90\n15\n100\nAcDbAssocGeomDependency\n 90\n0\n290\n1\n  1\n"
                + edge
                + "\n290\n0\n";
            const string listed =
                "  0\nCLASS\n  1\nACDBASSOCGEOMDEPENDENCY\n  2\nAcDbAssocGeomDependency\n  3\nObjectDBX Classes\n"
                + " 90\n1025\n280\n0\n281\n0\n";
            int at = text.IndexOf(
                "  0\nENDSEC",
                text.IndexOf("CLASSES", System.StringComparison.Ordinal),
                System.StringComparison.Ordinal
            );
            text = text.Insert(at, listed);
            at = text.IndexOf(
                "  0\nENDSEC",
                text.IndexOf("  2\nOBJECTS", System.StringComparison.Ordinal),
                System.StringComparison.Ordinal
            );
            return text.Insert(at, record);
        }

        [Theory]
        [InlineData("AcDbAssocSingleEdgePersSubentId", "AC1032", false)]
        [InlineData("AcDbAssocOtherPersSubentId", "AC1032", true)]
        [InlineData("AcDbAssocOtherPersSubentId", "AC1027", true)]
        [InlineData("AcDbAssocOtherPersSubentId", "AC1024", false)]
        public void AnEdgeNameOfNoNumber_IsLeftOutOfADwgOfR2013OrLater(string edge, string version, bool left)
        {
            DwgWriter.ToDwg(Text(edge), version, out IDictionary<string, int> leftOut);

            Assert.Equal(left, leftOut.Keys.Contains("ACDBASSOCGEOMDEPENDENCY"));
        }
    }
}
