using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Saving the associative records of surfaces, arrays and dynamic blocks into another version: the pointers AutoCAD
    /// reads by their place, and the layouts AutoCAD 2021 writes before and after R2013.
    /// </summary>
    public class DxfAssocSaveTests
    {
        private const string Surface = "F001";

        // A drawing of R2018 with a lofted surface (no data, so no version before its own takes it), a line, and the
        // records given, each as "code=value|code=value", in OBJECTS.
        private static DxfDatabase Drawing(params string[] records)
        {
            DxfDatabase db = DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")));
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            string text = db.ToText();
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var added = new StringBuilder();

            foreach (string record in records)
            {
                foreach (string group in record.Replace("LINE", line.Handle).Split('|'))
                {
                    int at = group.IndexOf('=');
                    added.Append(group.Substring(0, at)).Append(nl).Append(group.Substring(at + 1)).Append(nl);
                }
            }

            int objects = text.IndexOf(nl + "OBJECTS" + nl, StringComparison.Ordinal);
            int end = text.IndexOf("ENDSEC", objects, StringComparison.Ordinal);
            end = text.LastIndexOf('0', end) - 2;
            text = text.Insert(end, added.ToString());

            string surface =
                "0"
                + nl
                + "LOFTEDSURFACE"
                + nl
                + "5"
                + nl
                + Surface
                + nl
                + "100"
                + nl
                + "AcDbEntity"
                + nl
                + "8"
                + nl
                + "0"
                + nl
                + "100"
                + nl
                + "AcDbModelerGeometry"
                + nl
                + "70"
                + nl
                + "1"
                + nl
                + "310"
                + nl
                + "AB12"
                + nl
                + "100"
                + nl
                + "AcDbSurface"
                + nl
                + "71"
                + nl
                + "6"
                + nl
                + "72"
                + nl
                + "6"
                + nl
                + "100"
                + nl
                + "AcDbLoftedSurface"
                + nl;
            int entities = text.IndexOf(nl + "ENTITIES" + nl, StringComparison.Ordinal);
            end = text.IndexOf("ENDSEC", entities, StringComparison.Ordinal);
            end = text.LastIndexOf('0', end) - 2;
            return DxfDatabase.Parse(text.Insert(end, surface));
        }

        private static List<DwgAnswerKey.Record> Saved(DxfDatabase db, string version, out IReadOnlyList<string> said)
        {
            var stream = new MemoryStream();
            said = db.Save(stream, version);
            return DwgAnswerKey.Parse(stream.ToArray());
        }

        private static List<DwgAnswerKey.Record> Saved(DxfDatabase db, string version) => Saved(db, version, out _);

        // The groups of the record of the handle from its first subclass on, as "code=value".
        private static string Body(List<DwgAnswerKey.Record> records, string handle)
        {
            DwgAnswerKey.Record record = records.Single(r =>
                r.Groups.Any(g => (g.Key == 5 || g.Key == 105) && g.Value.Trim() == handle)
            );
            return string.Join(
                "|",
                record
                    .Groups.SkipWhile(g => g.Key != 100)
                    .Where(g => g.Key != 999)
                    .Select(g => g.Key + "=" + g.Value.Trim())
            );
        }

        private static string Object(string type, string handle, string rest) =>
            "0=" + type + "|5=" + handle + "|102={ACAD_REACTORS|330=C|102=}|330=C|" + rest;

        [Theory]
        [InlineData(
            "ACDBASSOCDEPENDENCY",
            "100=AcDbAssocDependency|90=2|90=0|290=1|290=1|290=1|90=-2147483648|330=F001|290=0|330=0|90=-32768",
            "100=AcDbAssocDependency|90=2|90=0|290=1|290=1|290=1|90=-2147483648|330=0|290=0|330=0|90=-32768"
        )]
        [InlineData(
            "BLOCKMOVEACTION",
            "100=AcDbBlockAction|70=1|91=5|71=2|330=F001|330=LINE|1010=0.0|1020=0.0|1030=0.0",
            "100=AcDbBlockAction|70=1|91=5|71=2|330=0|330=LINE|1010=0.0|1020=0.0|1030=0.0"
        )]
        [InlineData(
            "XRECORD",
            "100=AcDbXrecord|280=1|90=2|330=F001|330=LINE",
            "100=AcDbXrecord|280=1|90=2|330=0|330=LINE"
        )]
        [InlineData("DIMASSOC", "100=AcDbDimAssoc|330=F001|90=1|70=0", "100=AcDbDimAssoc|330=0|90=1|70=0")]
        public void APointerThatIsReadByItsPlace_IsWrittenAsNone_WhereWhatItNamesIsLeftOut(
            string type,
            string groups,
            string expected
        )
        {
            DxfDatabase db = Drawing(Object(type, "F002", groups));
            string line = db.ModelSpace.Single(e => e is DxfLine && e.Handle != Surface).Handle;

            List<DwgAnswerKey.Record> saved = Saved(db, "AC1024", out IReadOnlyList<string> said);

            Assert.Contains("LOFTEDSURFACE 1", string.Join(" ", said));
            Assert.Equal(expected.Replace("LINE", line), Body(saved, "F002"));
        }

        [Fact]
        public void APointerElsewhere_StillGoesWithWhatItNames_AndSoDoesAReactor()
        {
            DxfDatabase db = Drawing(
                "0=ACDBSOMETHING|5=F002|102={ACAD_REACTORS|330=F001|102=}|330=C|100=AcDbSomething|340=F001|70=1",
                Object("ACDBASSOCDEPENDENCY", "F003", "100=AcDbAssocDependency|90=2|330=0")
                    .Replace("330=C|102=}", "330=F001|102=}")
            );

            List<DwgAnswerKey.Record> saved = Saved(db, "AC1024");

            Assert.Equal("100=AcDbSomething|70=1", Body(saved, "F002"));
            DwgAnswerKey.Record dependency = saved.Single(r => r.Type == "ACDBASSOCDEPENDENCY");
            Assert.DoesNotContain(dependency.Groups, g => g.Key == 330 && g.Value.Trim() == Surface);
            Assert.DoesNotContain(dependency.Groups.TakeWhile(g => g.Key != 100), g => g.Key == 330 && g.Value == "0");
        }

        [Fact]
        public void ExtendedDataNamingWhatIsLeftOut_NamesNothing()
        {
            DxfDatabase db = Drawing(Object("XRECORD", "F002", "100=AcDbXrecord|280=1|1001=ACAD|1005=F001|1005=LINE"));
            string line = db.ModelSpace.Single(e => e is DxfLine && e.Handle != Surface).Handle;

            List<DwgAnswerKey.Record> saved = Saved(db, "AC1024");

            Assert.Equal("100=AcDbXrecord|280=1|1001=ACAD|1005=0|1005=" + line, Body(saved, "F002"));
        }

        // The arguments of an action: an edge that is an arc, an ellipse, and a composite of a line and an arc.
        private const string Arc =
            "90=11|10=1.0|20=0.0|30=0.0|10=0.0|20=0.0|30=1.0|10=1.0|20=0.0|30=0.0|40=5.0|40=0.0|40=3.0";
        private const string Ellipse =
            "90=17|10=1.0|20=0.0|30=0.0|10=0.0|20=0.0|30=1.0|10=1.0|20=0.0|30=0.0|40=10.0|40=5.0|40=0.0|40=3.0";
        private const string Segment = "90=23|10=1.0|20=0.0|30=0.0|10=2.0|20=0.0|30=0.0";

        private static string Edge(string curve, bool later) =>
            "100=AcDbAssocActionParam|"
            + (later ? "90=1|" : "")
            + "90=0|1=|100=AcDbAssocSingleDependencyActionParam|90=0|330=0|100=AcDbAssocEdgeActionParam|90=0|330=0|290=1|"
            + curve;

        private static string Closed(string curve) => curve + "|40=0.0";

        [Theory]
        [InlineData("arc")]
        [InlineData("ellipse")]
        [InlineData("composite")]
        [InlineData("segment")]
        public void TheArgumentOfAnAction_IsWrittenInTheLayoutOfTheVersion(string kind)
        {
            string early =
                kind == "arc" ? Arc
                : kind == "ellipse" ? Ellipse
                : kind == "segment" ? Segment
                : "90=47|90=2|" + Segment + "|" + Arc;
            string late = kind == "segment" ? early : Closed(early);
            DxfDatabase db = Drawing(Object("ACDBASSOCEDGEACTIONPARAM", "F002", Edge(late, true)));

            var down = new MemoryStream();
            db.Save(down, "AC1024");
            Assert.Equal(Edge(early, false), Body(DwgAnswerKey.Parse(down.ToArray()), "F002"));

            down.Position = 0;
            List<DwgAnswerKey.Record> up = Saved(DxfDatabase.Open(down), "AC1032");
            Assert.Equal(Edge(late, true), Body(up, "F002"));
        }

        private const string Parameters = "90=1|360=F004|90=0|90=1|1=ExtrusionHeight|90=1|90=1|40=40.5|330=0|330=0";

        private static string Action(bool later) =>
            "100=AcDbAssocAction|90="
            + (later ? 2 : 1)
            + "|90=0|330=C|360=F003|90=1|90=2|90=1|360=F004"
            + (later ? "|90=0|" + Parameters : "");

        private static string ActionBody(bool later) =>
            "100=AcDbAssocActionBody|90="
            + (later ? 2 : 1)
            + (later ? "" : "|100=AcDbAssocParamBasedActionBody|90=0|90=0|" + Parameters)
            + "|100=AcDbAssocSurfaceActionBody|90=0|330=0|290=0";

        // The reactor and the owner of the record of a handle.
        private static string[] Owners(List<DwgAnswerKey.Record> records, string handle) =>
            records
                .Single(r => r.Groups.Any(g => g.Key == 5 && g.Value.Trim() == handle))
                .Groups.TakeWhile(g => g.Key != 100)
                .Where(g => g.Key == 330)
                .Select(g => g.Value.Trim())
                .ToArray();

        [Fact]
        public void TheParametersOfASurfaceAction_GoIntoItsBodyBeforeR2013_AndComeBack()
        {
            DxfDatabase db = Drawing(
                Object("ACDBASSOCACTION", "F002", Action(true)),
                Object("ACDBASSOCEXTRUDEDSURFACEACTIONBODY", "F003", ActionBody(true)),
                "0=ACDBASSOCPATHACTIONPARAM|5=F004|102={ACAD_REACTORS|330=F002|102=}|330=F002|100=AcDbAssocPathActionParam|90=0"
            );

            var down = new MemoryStream();
            db.Save(down, "AC1024");
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(down.ToArray());
            Assert.Equal(Action(false), Body(records, "F002"));
            Assert.Equal(ActionBody(false), Body(records, "F003"));
            Assert.Equal(new[] { "F003", "F003" }, Owners(records, "F004"));

            down.Position = 0;
            List<DwgAnswerKey.Record> up = Saved(DxfDatabase.Open(down), "AC1032");
            Assert.Equal(Action(true), Body(up, "F002"));
            Assert.Equal(ActionBody(true), Body(up, "F003"));
            Assert.Equal(new[] { "F002", "F002" }, Owners(up, "F004"));
        }
    }
}
