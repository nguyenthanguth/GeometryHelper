using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A damaged DXF that has lost a dictionary: its records of data are left out by the recovery, as AutoCAD 2021 leaves out an
    /// object whose owner is not in the file, and one another dictionary still lists is its own again.
    /// </summary>
    public class DxfRecoverOrphanTests
    {
        private static DxfDatabase Recovered(string text, out DxfRepairReport report) =>
            DxfDatabase.Recover(new MemoryStream(Encoding.UTF8.GetBytes(text)), out report);

        private static DxfDatabase Drawing(out DxfDBDictionary data, out DxfDBDictionary below)
        {
            var database = new DxfDatabase("AC1032");
            data = new DxfDBDictionary();
            database.NamedObjectsDictionary.SetAt("G24DATA", data);
            below = new DxfDBDictionary();
            data.SetAt("BELOW", below);
            below.SetAt("ONE", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "one") } });
            data.SetAt("TWO", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "two") } });
            return database;
        }

        // The text of a drawing without the record of the handle.
        private static string Without(string text, string handle) =>
            Regex.Replace(text, "  0\r?\nDICTIONARY\r?\n  5\r?\n" + handle + "\r?\n(.|\n)*?(?=  0\r?\n)", string.Empty);

        [Fact]
        public void TheDataOfALostDictionary_IsLeftOutWithWhatItOwns()
        {
            DxfDatabase database = Drawing(out DxfDBDictionary data, out DxfDBDictionary below);

            DxfDatabase recovered = Recovered(Without(database.ToText(), data.Handle), out DxfRepairReport report);
            string saved = recovered.ToText();

            Assert.DoesNotContain("one", saved.Split('\n').Select(l => l.Trim()));
            Assert.DoesNotContain("two", saved.Split('\n').Select(l => l.Trim()));
            Assert.Equal(0, DxfDatabase.Parse(saved).Audit(false).CountOf(DxfRepairKind.BadOwner));
            Assert.Equal(1, report.Repairs.Count(r => r.Handle == below.Handle && r.IsFixed));
        }

        [Fact]
        public void ADictionaryOfALostOwnerThatIsListed_IsItsListersAgain()
        {
            DxfDatabase database = Drawing(out DxfDBDictionary data, out DxfDBDictionary below);
            string text = database.ToText().Replace("\r\n", "\n");

            // The owner (330) of BELOW made a handle no record has; DATA lists it still.
            int at = text.IndexOf("  0\nDICTIONARY\n  5\n" + below.Handle + "\n", System.StringComparison.Ordinal);
            int owner = text.IndexOf("330\n" + data.Handle + "\n100\n", at, System.StringComparison.Ordinal);
            Assert.True(at > 0 && owner > at);
            text = text.Substring(0, owner) + "330\nFFF0\n" + text.Substring(owner + 5 + data.Handle.Length);

            string saved = Recovered(text, out DxfRepairReport _).ToText();

            Assert.Contains("one", saved.Split('\n').Select(l => l.Trim()));
            Assert.Equal(0, DxfDatabase.Parse(saved).Audit(false).CountOf(DxfRepairKind.BadOwner));
        }

        [Fact]
        public void TheDrawOrderTableOfALostDictionary_IsLeftOut()
        {
            var database = new DxfDatabase("AC1032");
            var lines = new[]
            {
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)),
                new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0)),
            };
            lines.ToList().ForEach(l => database.ModelSpace.AppendEntity(l));
            database.ModelSpace.CreateDrawOrderTable().MoveToTop(new[] { lines[0] });
            string text = database.ToText().Replace("\r\n", "\n");
            Match table = Regex.Match(
                text,
                "  0\nSORTENTSTABLE\n  5\n[0-9A-F]+\n(?:102\n[^\n]*\n330\n[^\n]*\n102\n\\}\n)?330\n([0-9A-F]+)\n"
            );
            Assert.True(table.Success);

            string saved = Recovered(Without(text, table.Groups[1].Value), out DxfRepairReport report).ToText();

            Assert.DoesNotContain(
                "SORTENTSTABLE",
                saved.Split('\n').Select(l => l.Trim()).SkipWhile(l => l != "OBJECTS")
            );
            Assert.Equal(0, DxfDatabase.Parse(saved).Audit(false).CountOf(DxfRepairKind.BadOwner));
        }

        [Theory]
        [InlineData("ACAD_EVAL_GRAPH", "AcDbEvalGraph")]
        [InlineData("BLOCKVISIBILITYPARAMETER", "AcDbEvalExpr")]
        public void AnObjectOfADynamicBlockWhoseOwnerIsLost_IsLeftOut(string type, string marker)
        {
            string text = new DxfDatabase("AC1032").ToText().Replace("\r\n", "\n");
            int end = text.LastIndexOf("  0\nENDSEC\n", System.StringComparison.Ordinal);
            text = text.Insert(end, "  0\n" + type + "\n  5\nEEE2\n330\nDEAD\n100\n" + marker + "\n 96\n0\n");

            string saved = Recovered(text, out DxfRepairReport report).ToText();

            Assert.DoesNotContain("EEE2", saved.Split('\n').Select(l => l.Trim()));
            Assert.Contains(report.Repairs, r => r.Handle == "EEE2" && r.IsFixed);
        }

        // An evaluation graph owns the nodes of a dynamic block by group 360: one it still names is not lost.
        [Fact]
        public void ANodeOfAWrongOwnerThatItsGraphHolds_IsTheGraphsAgain()
        {
            var database = new DxfDatabase("AC1032");
            string root = database.NamedObjectsDictionary.Handle;
            string text = database.ToText().Replace("\r\n", "\n");
            int end = text.LastIndexOf("  0\nENDSEC\n", System.StringComparison.Ordinal);
            text = text.Insert(
                end,
                "  0\nACAD_EVAL_GRAPH\n  5\nEEE1\n330\n"
                    + root
                    + "\n100\nAcDbEvalGraph\n360\nEEE2\n"
                    + "  0\nBLOCKVISIBILITYPARAMETER\n  5\nEEE2\n330\nDEAD\n100\nAcDbEvalExpr\n 96\n0\n"
            );

            string saved = Recovered(text, out DxfRepairReport report).ToText().Replace("\r\n", "\n");

            Assert.Contains("BLOCKVISIBILITYPARAMETER\n  5\nEEE2\n330\nEEE1\n", saved);
            Assert.Contains(report.Repairs, r => r.Handle == "EEE2" && r.Action == DxfRepairAction.Fixed);
        }
    }
}
