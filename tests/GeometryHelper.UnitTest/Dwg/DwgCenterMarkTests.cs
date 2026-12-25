using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The action that ties a center mark to its circle, as AutoCAD 2021 writes one: kept by a DWG of R2010 and R2018, in
    /// the form of each version, and given that of R2010 by a save of a drawing of R2010 that holds the form of R2018.
    /// </summary>
    public class DwgCenterMarkTests
    {
        // The value of an action: a name and one value with the pointer it comes from, then the parameter's own.
        private static string Named(string name, string value) =>
            "90=0|1=" + name + "|90=0|90=1|" + value + "|330=0|330=0";

        private static readonly string Values =
            "90=0|90=1|360=F4|90=0|90=3|"
            + Named("HorizontalStartExtension", "40=1.0E+60")
            + "|"
            + Named("CenterDepId", "330=F5")
            + "|90=0|1=EdgeRefDirectionEnding|90=0|90=2|90=1|330=0|90=1|330=0|330=0";

        private const string Edge =
            "100=AcDbAssocSingleDependencyActionParam|90=0|330=F6|100=AcDbAssocEdgeActionParam|90=0|330=0|290=1|90=11"
            + "|10=100.0|20=100.0|30=0.0|10=0.0|20=0.0|30=1.0|10=1.0|20=0.0|30=0.0|40=25.0|40=0.0|40=2.0";

        private static readonly Dictionary<string, string> Later = new Dictionary<string, string>
        {
            ["F2"] = "100=AcDbAssocAction|90=2|90=0|330=F1|360=F3|90=1|90=2|90=2|360=F6|360=F5|" + Values,
            ["F3"] = "100=AcDbAssocActionBody|90=2|100=AcDbSmartCenterActionBody|90=0",
            ["F4"] = "100=AcDbAssocActionParam|90=1|90=0|1=InputEdge|" + Edge + "|40=0.0",
        };

        private static readonly Dictionary<string, string> Earlier = new Dictionary<string, string>
        {
            ["F2"] = "100=AcDbAssocAction|90=1|90=0|330=F1|360=F3|90=1|90=2|90=2|360=F6|360=F5",
            ["F3"] =
                "100=AcDbAssocActionBody|90=1|100=AcDbAssocParamBasedActionBody|90=0|"
                + Values
                + "|100=AcDbSmartCenterActionBody|90=0",
            ["F4"] = "100=AcDbAssocActionParam|90=0|1=InputEdge|" + Edge,
        };

        // A drawing of the version with a circle and an INSERT, and the records of the form of R2018.
        private static DxfDatabase Drawing(string version)
        {
            DxfDatabase made = DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032")));
            var circle = new DxfCircle(new GeoPoint3(100, 100, 0), new GeoVector3(0, 0, 1), 25);
            made.ModelSpace.AppendEntity(circle);
            made.File.AddClass("ACDBASSOCGEOMDEPENDENCY", "AcDbAssocGeomDependency", 1025);
            // The network is held by the drawing's dictionary; what nothing holds a DWG leaves out.
            string network = made.NamedObjectsDictionary.Add("ACAD_ASSOCNETWORK", "ACDBASSOCNETWORK", _ => { }).Handle;

            var blank = new MemoryStream();
            made.Save(blank, version);
            string text = Encoding.UTF8.GetString(blank.ToArray());
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            string held =
                "100=AcDbAssocAction|90=1|90=0|330=0|360=0|90=1|90=0|90=0|100=AcDbAssocNetwork|90=0|90=1|90=1";
            var records = new[]
            {
                "0=ACDBASSOCACTION|5=F2|330=F1|" + Later["F2"],
                "0=AcDbCenterMarkActionBody|5=F3|330=F2|" + Later["F3"],
                "0=ACDBASSOCEDGEACTIONPARAM|5=F4|330=F2|" + Later["F4"],
                "0=ACDBASSOCDEPENDENCY|5=F5|330=F2|" + Dependency(circle.Handle, 1, 2),
                "0=ACDBASSOCGEOMDEPENDENCY|5=F6|330=F2|"
                    + Dependency(circle.Handle, 0, 1)
                    + "|100=AcDbAssocGeomDependency|90=0|290=1|1=AcDbAssocSingleEdgePersSubentId|290=0",
            };
            string nothing = "0" + nl + "ACDBASSOCNETWORK" + nl;
            int own = text.IndexOf(
                nothing,
                text.IndexOf(nl + "OBJECTS" + nl, StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            int next = own + nothing.Length + Regex.Match(text.Substring(own + nothing.Length), "\n *0\r?\n").Index + 1;
            var body = new StringBuilder();
            Groups(body, (held + "|360=F2|90=0").Split('|'), nl);
            text = text.Insert(next, body.ToString());
            var added = new StringBuilder();

            Groups(added, records.SelectMany(r => r.Replace("330=F1", "330=" + network).Split('|')), nl);

            int objects = text.IndexOf(nl + "OBJECTS" + nl, StringComparison.Ordinal);
            int end = text.IndexOf("ENDSEC", objects, StringComparison.Ordinal);
            end = text.LastIndexOf('0', end);
            end = text.LastIndexOf(nl, end, StringComparison.Ordinal) + nl.Length;
            return DxfDatabase.Parse(text.Insert(end, added.ToString()));
        }

        private static void Groups(StringBuilder to, IEnumerable<string> groups, string nl)
        {
            foreach (string group in groups)
            {
                int at = group.IndexOf('=');
                to.Append(group.Substring(0, at)).Append(nl).Append(group.Substring(at + 1)).Append(nl);
            }
        }

        private static string Dependency(string on, int flag, int order) =>
            "100=AcDbAssocDependency|90=2|90=0|290=1|290="
            + flag
            + "|290=1|290=1|90=0|330="
            + on
            + "|290=0|330=0|330=0|360=0|90="
            + order;

        // The groups of a record from its first subclass to its extended data, the reals written one way.
        private static string Body(IEnumerable<DwgAnswerKey.Record> records, string type)
        {
            DwgAnswerKey.Record record = records.Single(r => r.Type == type);
            return Normal(
                string.Join(
                    "|",
                    record
                        .Groups.SkipWhile(g => g.Key != 100)
                        .Where(g => g.Key != 999)
                        .Select(g => g.Key + "=" + g.Value.Trim())
                )
            );
        }

        private static string Normal(string groups) =>
            string.Join(
                "|",
                groups
                    .Split('|')
                    .Select(g =>
                    {
                        int at = g.IndexOf('=');
                        int code = int.Parse(g.Substring(0, at), System.Globalization.CultureInfo.InvariantCulture);
                        string value = g.Substring(at + 1);
                        bool real = (code >= 10 && code <= 39) || (code >= 40 && code <= 59);
                        return code
                            + "="
                            + (
                                real && Numbers.TryRead(value, out double number)
                                    ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                                    : value.ToUpperInvariant()
                            );
                    })
            );

        private static void AssertForm(Dictionary<string, string> form, byte[] dxf)
        {
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(dxf);
            string network = records
                .Single(r => r.Type == "ACDBASSOCNETWORK")
                .Groups.Single(g => g.Key == 5)
                .Value.Trim();
            Assert.Equal(Normal(form["F2"].Replace("330=F1", "330=" + network)), Body(records, "ACDBASSOCACTION"));
            Assert.Equal(Normal(form["F3"]), Body(records, "AcDbCenterMarkActionBody"));
            Assert.Equal(Normal(form["F4"]), Body(records, "ACDBASSOCEDGEACTIONPARAM"));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ACenterMarksTie_IsKeptByADwg_InTheFormOfItsVersion(string version)
        {
            var dwg = new MemoryStream();
            DwgWriter.Write(Drawing("AC1032"), dwg, version);
            dwg.Position = 0;
            var dxf = new MemoryStream();
            DwgReader.Open(dwg).Save(dxf);

            AssertForm(version == "AC1024" ? Earlier : Later, dxf.ToArray());
        }

        [Fact]
        public void ADrawingOfR2010WithTheActionsOfR2018_IsSavedWithThoseOfR2010()
        {
            var saved = new MemoryStream();
            Drawing("AC1024").Save(saved);

            AssertForm(Earlier, saved.ToArray());
        }

        [Fact]
        public void ACenterMarksTie_GoesToR2010AndBack()
        {
            var down = new MemoryStream();
            Drawing("AC1032").Save(down, "AC1024");
            AssertForm(Earlier, down.ToArray());

            var up = new MemoryStream();
            DxfDatabase.Parse(Encoding.UTF8.GetString(down.ToArray())).Save(up, "AC1032");
            AssertForm(Later, up.ToArray());
        }
    }
}
