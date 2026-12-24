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
            "ACDBASSOCARRAYACTIONBODY|AcDbAssocArrayActionBody",
            "ACDBASSOCARRAYMODIFYACTIONBODY|AcDbAssocArrayModifyActionBody",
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

        // ---- the items of an array changed one by one ----

        private const string Turn = "|40=0|40=-1|40=0|40=5|40=1|40=0|40=0|40=7|40=0|40=0|40=1|40=0|40=0|40=0|40=0|40=1";
        private const string Shift =
            "|40=1|40=0|40=0|40=1|40=0|40=1|40=0|40=30|40=0|40=0|40=1|40=0|40=0|40=0|40=0|40=1";

        // An item as AutoCAD 2021 writes it: its place, its flags (4 a matrix for the point, 2 a matrix more for an item moved
        // by itself, 8 the INSERT that draws it, 16 the body of its replacement, 1 erased: no INSERT), then what they say.
        private static string Item(int column, int flags, string rest) =>
            "|100=AcDbAssocArrayItem|90=0|90=" + column + "|90=0|90=0|90=" + flags + rest;

        private const string Place = "|11=20|21=15|31=0";

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        [InlineData("AC1024")]
        [InlineData("AC1015")]
        public void TheItemsOfAnArrayChangedOneByOne_AreWrittenAndReadAgain(string version)
        {
            string array = null;
            string change = null;
            string text = Drawing(root =>
            {
                string drawn = "|330=" + root;
                string replaced = Item(1, 24, Place + drawn + "|330=F002");
                array =
                    "100=AcDbAssocArrayActionBody|90=1|1=AcDbAssocArrayRectangularParameters|90=0|90=6|1=AcDbAssocArrayItem"
                    + Item(0, 8, Place + drawn)
                    + replaced
                    + Item(2, 42, Place + Shift + drawn)
                    + Item(3, 46, Turn + Shift + drawn)
                    + Item(4, 1, Place)
                    + Item(5, 12, Turn + drawn)
                    + Turn;
                change =
                    "100=AcDbAssocArrayActionBody|90=1|1=AcDbAssocArrayModifyParameters|90=0|90=1|1=AcDbAssocArrayItem"
                    + replaced
                    + Shift
                    + "|100=AcDbAssocArrayModifyActionBody|90=0|90=1|90=1|90=0|90=0";
                return Object("ACDBASSOCARRAYACTIONBODY", "F001", root, "100=AcDbAssocActionBody|90=2|" + array)
                    + Object("ACDBASSOCARRAYMODIFYACTIONBODY", "F002", root, "100=AcDbAssocActionBody|90=2|" + change);
            });

            byte[] dwg = DwgWriter.ToDwg(text, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            byte[] back = DwgReader.ToDxf(dwg);
            Assert.Equal(Expected(array), Body(back, "ACDBASSOCARRAYACTIONBODY"));
            Assert.Equal(Expected(change), Body(back, "ACDBASSOCARRAYMODIFYACTIONBODY"));
        }

        private static string[] Body(byte[] dxf, string type) =>
            Groups(dxf, type).SkipWhile(g => g != "100=AcDbAssocArrayActionBody").ToArray();

        // ---- the persistent names beside a trimmed surface ----

        [Theory]
        [InlineData("40=-10|40=0")]
        [InlineData("40=0|40=-5")]
        public void TheRealsOfAPersistentSubentityManager_StayAmongItsNumbers(string reals)
        {
            // As AutoCAD 2021's DXF gives them where a surface is trimmed, by a circle of radius 10 and by a line: two reals
            // follow the tag 1001 and its count.
            string groups =
                "100=AcDbAssocPersSubentManager|90=2|90=3|90=0|90=2|90=4|90=1|90=2|90=7|90=8|90=1|90=1000000000"
                + "|90=1001|90=2|"
                + reals
                + "|90=16|90=1|290=0";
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

        /// <summary>The bytes of the one record of vertex identifiers of a DWG, as hexadecimal digits.</summary>
        private static string Identifiers(byte[] dwg)
        {
            DwgAnswerKey.Record record = Assert.Single(DwgAnswerKey.Parse(DwgReader.ToDxf(dwg)), r =>
                r.Type == "XRECORD" && r.Groups.Any(g => g.Value.Trim() == "VERTEXIDENTIFIER")
            );
            return record.Groups.First(g => g.Key == 310).Value.Trim();
        }

        [Fact]
        public void TheVertexIdentifiersOfALayoutThatIsNotCurrent_AreKeptBeforeR2010()
        {
            // The polyline stands in the block of a second layout, which the DXF gives in BLOCKS.
            string text = PolylineWithIdentifiers();
            int at = text.IndexOf("  0\nLWPOLYLINE", StringComparison.Ordinal);
            int end = text.IndexOf("  0\nENDSEC", at, StringComparison.Ordinal);
            string polyline = text.Substring(at, end - at);
            text = text.Remove(at, end - at);
            int owner = polyline.IndexOf("330\n", StringComparison.Ordinal) + 4;
            polyline = polyline.Substring(0, owner) + "E001" + polyline.Substring(polyline.IndexOf('\n', owner));
            at = text.IndexOf(
                "  0\nENDTAB",
                text.IndexOf("  2\nBLOCK_RECORD\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            text = text.Insert(
                at,
                "  0\nBLOCK_RECORD\n  5\nE001\n330\n1\n100\nAcDbSymbolTableRecord\n100\nAcDbBlockTableRecord\n  2\n*Paper_Space0\n"
                    + "340\n0\n 70\n0\n280\n1\n281\n0\n"
            );
            at = text.IndexOf(
                "  0\nENDSEC",
                text.IndexOf("  2\nBLOCKS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            text = text.Insert(
                at,
                "  0\nBLOCK\n  5\nE002\n330\nE001\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockBegin\n  2\n*Paper_Space0\n 70\n0\n"
                    + " 10\n0.0\n 20\n0.0\n 30\n0.0\n  3\n*Paper_Space0\n  1\n\n"
                    + polyline
                    + "  0\nENDBLK\n  5\nE003\n330\nE001\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockEnd\n"
            );

            Assert.Equal("030000000300000001000000", Identifiers(DwgWriter.ToDwg(text, "AC1015")));
        }

        [Fact]
        public void TheVertexIdentifiersOfAPolylineEditedSince_ReplaceThoseOfTheRecord()
        {
            // The record a file of R2000 had, of three vertices, beside the polyline of two it is now.
            string text = PolylineWithIdentifiers();
            int at = text.IndexOf("102\n{ACAD_REACTORS\n330\nF001", StringComparison.Ordinal);
            string polyline = Records(text).Single(r => r.Type == "LWPOLYLINE").Key.Split(':')[1];
            text = text.Insert(at, "102\n{ACAD_XDICTIONARY\n360\nF002\n102\n}\n");
            at = text.IndexOf("  0\nACDBASSOCGEOMDEPENDENCY\n  5\n", StringComparison.Ordinal);
            text = text.Insert(
                at,
                Object("DICTIONARY", "F002", polyline, "100=AcDbDictionary|280=1|281=1|3=ACAD_XREC_ROUNDTRIP|360=F003")
                    + Object(
                        "XRECORD",
                        "F003",
                        "F002",
                        "100=AcDbXrecord|280=1|102=VERTEXIDENTIFIER|310=04000000030000000200000001000000"
                    )
            );

            Assert.Equal("030000000300000001000000", Identifiers(DwgWriter.ToDwg(text, "AC1015")));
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

        [Fact]
        public void ANetworkMadeSince_IsOneWithThatOfTheSurfaces_InTheDwg()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("assocsurface_AC1032")));
            var held = (DxfDBDictionary)db.ModelSpace.ExtensionDictionary["ACAD_ASSOCNETWORK"];
            Assert.False(held.Contains("ACAD_ASSOCNETWORK"));
            List<ulong> before = db
                .File.RawObjects.Single(o => o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK")
                .Actions.Select(a => a.Value)
                .ToList();
            string made = held.Add("ACAD_ASSOCNETWORK", "ACDBASSOCNETWORK", b =>
            {
                b.Group(100, "AcDbAssocAction");

                foreach (string value in new[] { "2", "0" })
                {
                    b.Group(90, value);
                }

                b.Group(330, "0");
                b.Group(360, "0");

                foreach (string value in new[] { "1", "0", "0", "0", "0", "0", "0" })
                {
                    b.Group(90, value);
                }

                b.Group(100, "AcDbAssocNetwork");

                for (int i = 0; i < 4; i++)
                {
                    b.Group(90, "0");
                }
            }).Handle;

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg));
            var again = (DxfDBDictionary)back.ModelSpace.ExtensionDictionary["ACAD_ASSOCNETWORK"];
            // Kept unread once more, under the handle the actions of the surfaces point at: the name is given it as the DWG
            // is written.
            Assert.False(again.Contains("ACAD_ASSOCNETWORK"));
            DwgRawObject network = Assert.Single(back.File.RawObjects, o =>
                o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK"
            );
            Assert.NotEqual(made, network.Handle.ToString("X", CultureInfo.InvariantCulture));
            Assert.Equal(before, network.Actions.Select(a => a.Value));
            // The network of the named object dictionary lists it once.
            var top = (DxfDBDictionary)back.NamedObjectsDictionary["ACAD_ASSOCNETWORK"];
            List<string> listed = back
                .File.TailOf(top["ACAD_ASSOCNETWORK"].Item, 0)
                .SkipWhile(g => g.TypeCode != 100 || g.Value.Trim() != "AcDbAssocNetwork")
                .Where(g => g.TypeCode == 330 || g.TypeCode == 360)
                .Select(g => g.Value.Trim())
                .ToList();
            Assert.Equal(listed.Distinct(), listed);
        }
    }
}
