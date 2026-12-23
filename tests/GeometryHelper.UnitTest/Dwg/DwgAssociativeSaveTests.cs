using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The records that make arrays, surfaces and constrained geometry associative stay in a DWG written of them: the
    /// curves a path array or a surface works on, the persistent names beside an offset surface, the constraints of model
    /// space in every version, and in a DWG read the records of the classes not decoded.
    /// </summary>
    public class DwgAssociativeSaveTests
    {
        private static readonly string[] Classes =
        {
            "ACDBASSOCNETWORK|AcDbAssocNetwork",
            "ACDBASSOCACTION|AcDbAssocAction",
            "ACDBASSOCEDGEACTIONPARAM|AcDbAssocEdgeActionParam",
            "ACDBASSOCVARIABLE|AcDbAssocVariable",
            "ACDBASSOCGEOMDEPENDENCY|AcDbAssocGeomDependency",
            "ACDBASSOCPERSSUBENTMANAGER|AcDbAssocPersSubentManager",
        };

        /// <summary>The groups <c>code=value</c> between bars of one record of the OBJECTS section.</summary>
        private static string Object(string type, string handle, string owner, string groups)
        {
            var text = new StringBuilder("  0\n" + type + "\n  5\n" + handle + "\n330\n" + owner + "\n");

            foreach (string group in groups.Split('|'))
            {
                int equals = group.IndexOf('=');
                text.Append(group.Substring(0, equals)).Append('\n').Append(group.Substring(equals + 1)).Append('\n');
            }

            return text.ToString();
        }

        /// <summary>A drawing of R2018 with the classes and, in its OBJECTS, the records made of the handle of its root dictionary.</summary>
        private static string Drawing(DxfDatabase db, Func<string, string> records)
        {
            string text = db.ToText().Replace("\r\n", "\n");
            var classes = new StringBuilder();

            foreach (string one in Classes.Where(c => !text.Contains("\n" + c.Split('|')[0] + "\n")))
            {
                string[] names = one.Split('|');
                classes
                    .Append("  0\nCLASS\n  1\n")
                    .Append(names[0])
                    .Append("\n  2\n")
                    .Append(names[1])
                    .Append("\n  3\nObjectDBX Classes\n 90\n1025\n280\n0\n281\n0\n");
            }

            int at = text.IndexOf(
                "  0\nENDSEC",
                text.IndexOf("CLASSES", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            text = text.Insert(at, classes.ToString());
            int objects = text.IndexOf("  2\nOBJECTS", StringComparison.Ordinal);
            string root = Records(text).First(r => r.Type == "DICTIONARY").Key.Split(':')[1];
            at = text.IndexOf("  0\nENDSEC", objects, StringComparison.Ordinal);
            return text.Insert(at, records(root));
        }

        private static string Drawing(Func<string, string> records) => Drawing(new DxfDatabase("AC1032"), records);

        private static List<DwgAnswerKey.Record> Records(string text) =>
            DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(text));

        /// <summary>The groups of the one record of <paramref name="type"/> past its first subclass marker, as <c>code=value</c>, numbers in one form.</summary>
        private static string[] Groups(byte[] dxf, string type)
        {
            DwgAnswerKey.Record record = Assert.Single(DwgAnswerKey.Parse(dxf), r => r.Type == type);
            return record
                .Groups.SkipWhile(g => g.Key != 100)
                .TakeWhile(g => g.Key < 1000)
                .Select(g => g.Key + "=" + Same(g.Value))
                .ToArray();
        }

        private static string Same(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                ? number.ToString("R", CultureInfo.InvariantCulture)
                : value.Trim();

        private static string[] Expected(string groups) =>
            groups.Split('|').Select(g => g.Split('=')[0] + "=" + Same(g.Split('=')[1])).ToArray();

        private static string Text(byte[] dxf) => Encoding.UTF8.GetString(dxf);

        // ---- the curve an action works on ----

        private const string Head =
            "100=AcDbAssocActionParam|90=1|90=0|1=RowProfile|100=AcDbAssocSingleDependencyActionParam|90=0|330=0"
            + "|100=AcDbAssocEdgeActionParam|90=0|330=0|290=1|";

        private const string Arc = "90=11|10=450|20=-26|30=0|10=0|20=0|30=1|10=1|20=0|30=0|40=56.5|40=0.5|40=2.5|40=0";

        private const string Ellipse =
            "90=17|10=200|20=0|30=0|10=1|20=0|30=0|10=0|20=1|30=0|40=100|40=40|40=0.5|40=2.5|40=0";

        private const string Spline =
            "90=42|70=0|70=0|90=3|40=1E-09|90=8|90=8|90=8|40=0|40=0|40=0|40=0|40=9|40=9|40=9|40=9|90=0|90=0|90=8"
            + "|90=4|90=8|90=8|10=0|20=200|30=0|10=20|20=230|30=0|10=60|20=300|30=0|10=170|20=240|30=0";

        private const string Line = "90=23|10=0|20=400|30=0|10=100|20=0|30=0";

        [Theory]
        [InlineData(Arc)]
        [InlineData(Ellipse)]
        [InlineData(Spline)]
        [InlineData("90=47|90=2|" + Line + "|" + Arc)]
        public void TheCurveOfAPathArray_IsWrittenAndReadAgain(string curve)
        {
            string text = Drawing(root => Object("ACDBASSOCEDGEACTIONPARAM", "F001", root, Head + curve));

            byte[] dwg = DwgWriter.ToDwg(text, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Equal(Expected(Head + curve), Groups(DwgReader.ToDxf(dwg), "ACDBASSOCEDGEACTIONPARAM"));
        }

        [Fact]
        public void TheCurveOfAnArcGoesToR2010_WithoutTheRealOfR2013()
        {
            string text = Drawing(root => Object("ACDBASSOCEDGEACTIONPARAM", "F001", root, Head + Arc));

            byte[] dwg = DwgWriter.ToDwg(text, "AC1024", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            string[] back = Groups(DwgReader.ToDxf(dwg), "ACDBASSOCEDGEACTIONPARAM");
            Assert.Equal(
                new[] { "40=56.5", "40=0.5", "40=2.5" },
                back.Where(g => g.StartsWith("40=", StringComparison.Ordinal))
            );
        }

        // ---- the persistent names beside a filleted surface ----

        [Fact]
        public void TheRealsOfAPersistentSubentityManager_StayAmongItsNumbers()
        {
            // As AutoCAD 2021's DXF gives them where surfaces were filleted with a radius of 10: two reals follow the tag 1001 and its count.
            const string groups =
                "100=AcDbAssocPersSubentManager|90=2|90=3|90=0|90=2|90=4|90=1|90=2|90=7|90=8|90=1|90=1000000000"
                + "|90=1001|90=2|40=-10|40=0|90=16|90=1|290=0";
            string text = Drawing(root => Object("ACDBASSOCPERSSUBENTMANAGER", "F001", root, groups));

            byte[] dwg = DwgWriter.ToDwg(text, "AC1032");

            Assert.Equal(Expected(groups), Groups(DwgReader.ToDxf(dwg), "ACDBASSOCPERSSUBENTMANAGER"));
        }

        // ---- what a surface names ----

        [Fact]
        public void ASurfacesFaceAndAShortValue_AreWrittenAndReadAgain()
        {
            const string dependency =
                "100=AcDbAssocDependency|90=2|90=0|290=1|290=1|290=1|290=1|90=0|330=0|290=0|330=0|330=0|360=0|90=2"
                + "|100=AcDbAssocGeomDependency|90=0|290=1|1=AcDbAssocAsmBasedEntityPersSubentId|90=0|90=1|90=9|290=0";
            const string variable =
                "100=AcDbAssocAction|90=2|90=0|330=0|360=0|90=9|90=0|90=0|90=0|90=0|90=0|90=0|100=AcDbAssocVariable"
                + "|90=2|1=Continuity|1=|1=|1=|70=1|290=0|290=0|90=0";
            string text = Drawing(root =>
                Object("ACDBASSOCGEOMDEPENDENCY", "F001", root, dependency)
                + Object("ACDBASSOCVARIABLE", "F002", root, variable)
            );

            byte[] back = DwgReader.ToDxf(DwgWriter.ToDwg(text, "AC1032"));

            Assert.Equal(Expected(dependency), Groups(back, "ACDBASSOCGEOMDEPENDENCY"));
            Assert.Equal(Expected(variable), Groups(back, "ACDBASSOCVARIABLE"));
        }

        // ---- the constraints of model space before R2007 ----

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AVariableOfModelSpace_IsWrittenBeforeR2007(string version)
        {
            DxfDatabase db = new DxfDatabase("AC1032");
            string model = db.ToText().Replace("\r\n", "\n");
            string space = Records(model)
                .First(r => r.Type == "BLOCK_RECORD" && r.Groups.Any(g => g.Value.Trim() == "*Model_Space"))
                .Key.Split(':')[1];
            const string network =
                "100=AcDbAssocAction|90=2|90=0|330=0|360=0|90=1|90=0|90=0|90=0|90=0|90=0|90=0|100=AcDbAssocNetwork"
                + "|90=0|90=1|90=1|360=F003|90=0";
            const string variable =
                "100=AcDbAssocAction|90=2|90=0|330=F002|360=0|90=1|90=0|90=0|90=0|90=0|90=0|90=0|100=AcDbAssocVariable"
                + "|90=2|1=d1|1=25|1=AcDbCalc:1.0|1=|40=25|290=0|290=0|90=0";
            string text = Drawing(db, root =>
                Object("DICTIONARY", "F001", space, "100=AcDbDictionary|281=1|3=ACAD_ASSOCNETWORK|360=F002")
                + Object("ACDBASSOCNETWORK", "F002", "F001", network)
                + Object("ACDBASSOCVARIABLE", "F003", "F002", variable)
            );

            byte[] dwg = DwgWriter.ToDwg(text, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Contains("40=25", Groups(DwgReader.ToDxf(dwg), "ACDBASSOCVARIABLE"));
        }

        // ---- the vertex identifiers of a polyline an association works on ----

        private static string PolylineWithIdentifiers()
        {
            DxfDatabase db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0)));
            var polyline = new DxfPolyline();
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            polyline.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            db.ModelSpace.AppendEntity(polyline);
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf("  0\nLWPOLYLINE", StringComparison.Ordinal);
            int body = text.IndexOf("100\nAcDbEntity", at, StringComparison.Ordinal);
            text = text.Insert(body, "102\n{ACAD_REACTORS\n330\nF001\n102\n}\n");
            int marker = text.IndexOf("100\nAcDbPolyline", at, StringComparison.Ordinal);
            int end = text.IndexOf("\n  0\n", marker, StringComparison.Ordinal);
            string vertices =
                "100\nAcDbPolyline\n 90\n2\n 70\n0\n 10\n0.0\n 20\n0.0\n 91\n3\n 10\n100.0\n 20\n0.0\n 91\n1";
            text = text.Substring(0, marker) + vertices + text.Substring(end);
            const string dependency =
                "100=AcDbAssocDependency|90=2|90=0|290=1|290=1|290=1|290=1|90=0|330=0|290=0|330=0|330=0|360=0|90=1"
                + "|100=AcDbAssocGeomDependency|90=0|290=1|1=AcDbAssocSingleEdgePersSubentId|290=0";
            const string classes =
                "  0\nCLASS\n  1\nACDBASSOCGEOMDEPENDENCY\n  2\nAcDbAssocGeomDependency\n  3\nObjectDBX Classes\n"
                + " 90\n1025\n280\n0\n281\n0\n";
            at = text.IndexOf(
                "  0\nENDSEC",
                text.IndexOf("CLASSES", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            text = text.Insert(at, classes);
            string root = Records(text).First(r => r.Type == "DICTIONARY").Key.Split(':')[1];
            int objects = text.IndexOf("  2\nOBJECTS", StringComparison.Ordinal);
            at = text.IndexOf("  0\nENDSEC", objects, StringComparison.Ordinal);
            return text.Insert(at, Object("ACDBASSOCGEOMDEPENDENCY", "F001", root, dependency));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void TheVertexIdentifiers_AreKeptBeforeR2010_AndComeBack(string version)
        {
            byte[] earlier = DwgWriter.ToDwg(PolylineWithIdentifiers(), version);
            byte[] dxf = DwgReader.ToDxf(earlier);

            Assert.Contains("VERTEXIDENTIFIER", Text(dxf));

            byte[] later = DwgWriter.ToDwg(Text(dxf), "AC1032");

            Assert.Equal(
                new[] { "91=3", "91=1" },
                Groups(DwgReader.ToDxf(later), "LWPOLYLINE").Where(g => g.StartsWith("91=", StringComparison.Ordinal))
            );
        }

        // ---- the shape file's style of a reference ----

        [Fact]
        public void TheStyleOfAReferencesShapeFile_IsNamelessInTheDxfOfADwg()
        {
            string text = new DxfDatabase("AC1032").ToText().Replace("\r\n", "\n");
            int table = text.IndexOf("  2\nSTYLE\n", StringComparison.Ordinal);
            int at = text.IndexOf("  0\nENDTAB", table, StringComparison.Ordinal);
            text = text.Insert(
                at,
                "  0\nSTYLE\n  5\nF001\n100\nAcDbSymbolTableRecord\n100\nAcDbTextStyleTableRecord\n  2\nSHAPE|REF\n"
                    + " 70\n17\n 40\n0.0\n 41\n1.0\n 50\n0.0\n 71\n0\n 42\n2.4\n  3\nltypeshp.shx\n  4\n\n"
            );

            byte[] back = DwgReader.ToDxf(DwgWriter.ToDwg(text, "AC1032"));

            DwgAnswerKey.Record style = Assert.Single(DwgAnswerKey.Parse(back), r =>
                r.Type == "STYLE" && r.Groups.Any(g => g.Key == 3 && g.Value.Trim() == "ltypeshp.shx")
            );
            Assert.Equal(string.Empty, style.Groups.First(g => g.Key == 2).Value.Trim());
        }

        // ---- the classes not decoded ----

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void TheActionsOfASurface_AreKeptInADwgOfTheSameLayout(string version)
        {
            // An extruded surface offset by 10, both associative, as AutoCAD 2021 saved them.
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("assocsurface_AC1032")));

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            string[] names = DwgReader.Open(new MemoryStream(dwg)).File.RawObjects.Select(o => o.Name).ToArray();
            Assert.Contains("ACDBASSOCEXTRUDEDSURFACEACTIONBODY", names);
            Assert.Contains("ACDBASSOCOFFSETSURFACEACTIONBODY", names);
            Assert.Contains("ACDBASSOCACTION", names);
        }
    }
}
