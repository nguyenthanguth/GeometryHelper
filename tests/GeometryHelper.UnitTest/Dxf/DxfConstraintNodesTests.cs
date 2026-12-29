using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The nodes of a group of constraints that a spline, a block, an xline and a smooth constraint give: a drawing AutoCAD
    /// 2021 made headless of our own objects (<c>nodes-2010</c> and <c>nodes-2018</c>, the two layouts of one group), a fit
    /// spline smooth onto a line, a periodic rational spline and a block held by coincidences, a line parallel to an xline
    /// and one parallel to a ray.
    /// The library's saves in the other layout and in a DWG give the group AutoCAD itself writes.
    /// </summary>
    public class DxfConstraintNodesTests
    {
        private const string Group = "ACDBASSOC2DCONSTRAINTGROUP";

        [Theory]
        [InlineData("nodes-2018", "AC1024", "nodes-2010")]
        [InlineData("nodes-2010", "AC1032", "nodes-2018")]
        public void SavedInTheOtherLayout_TheGroupIsAsAutoCadWritesIt(string source, string version, string expected)
        {
            DxfDatabase drawing = Sample(source);
            var stream = new MemoryStream();

            IReadOnlyList<string> said = drawing.Save(stream, version);

            Assert.DoesNotContain(said, s => s.Contains(Group));
            Same(Groups(Sample(expected).ToText()), Groups(Encoding.UTF8.GetString(stream.ToArray())));
        }

        [Theory]
        [InlineData("nodes-2010", "AC1024", "nodes-2010")]
        [InlineData("nodes-2018", "AC1024", "nodes-2010")]
        [InlineData("nodes-2010", "AC1027", "nodes-2018")]
        [InlineData("nodes-2018", "AC1032", "nodes-2018")]
        public void SavedAsADwgAndReadAgain_TheGroupIsAsAutoCadWritesIt(string source, string version, string expected)
        {
            byte[] dwg = DwgWriter.ToDwg(Sample(source), version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            string back = DwgReader.Open(new MemoryStream(dwg)).ToText();
            Same(Groups(Sample(expected).ToText()), Groups(back));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void SavedAsADwgAndReadAgain_TheDependencyOnTheBlockKeepsItsPath(string version)
        {
            byte[] dwg = DwgWriter.ToDwg(Sample("nodes-2018"), version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            List<string> back = Dependencies(DwgReader.Open(new MemoryStream(dwg)).ToText());
            Assert.Single(back, d => d.Contains("AcDbImpBlockRefPathObjectId"));
            Assert.Equal(Dependencies(Sample("nodes-2018").ToText()), back);
        }

        // A DWG the library wrote of the drawing, which AutoCAD 2021 opened, audited with no error and solved: its bits are
        // those of AutoCAD's own DWG of these nodes, so a layout changed in the reader and the writer alike shows here.
        [Fact]
        public void ADwgOfTheseNodes_IsReadAsAutoCadWroteThem()
        {
            using (var dwg = new MemoryStream(Bytes("nodes-2018.dwg.gz")))
            {
                Same(Groups(Sample("nodes-2018").ToText()), Groups(DwgReader.Open(dwg).ToText()));
            }
        }

        [Fact]
        public void ADependencyOnAnObjectNamedInAWayNobodyKnows_IsSaidByASaveAsDwg()
        {
            string text = Sample("nodes-2018")
                .ToText()
                .Replace("AcDbImpBlockRefPathObjectId", "AcDbImpXrefPathObjectId");

            DwgWriter.ToDwg(DxfDatabase.Parse(text), "AC1032", out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut["ACDBASSOCGEOMDEPENDENCY"]);
        }

        [Theory]
        [InlineData("nodes-2010", "AC1032")]
        [InlineData("nodes-2018", "AC1024")]
        public void ANodeOfAClassNobodyKnows_IsLeftOutWithItsGroupAndSaid(string source, string version)
        {
            string text = Sample(source).ToText().Replace("AcG2SmoothConstraint", "AcNormalConstraint");
            var stream = new MemoryStream();

            IReadOnlyList<string> said = DxfDatabase.Parse(text).Save(stream, version);

            Assert.Contains(said, s => s.Contains(Group + " 1"));
            Assert.Empty(Groups(Encoding.UTF8.GetString(stream.ToArray())));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ANodeOfAClassNobodyKnows_IsSaidByASaveAsDwg(string version)
        {
            string text = Sample("nodes-2018").ToText().Replace("AcG2SmoothConstraint", "AcNormalConstraint");

            DwgWriter.ToDwg(DxfDatabase.Parse(text), version, out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut[Group]);
        }

        // The knots of the first node, a spline's, said to be more than they are: 2 147 483 647 of them took all the memory
        // there is, and fewer wrote a DWG AutoCAD refused.
        [Theory]
        [InlineData("2147483647", "AC1032")]
        [InlineData("1000", "AC1032")]
        [InlineData("2", "AC1032")]
        [InlineData("1000", "AC1027")]
        public void ASplineNodeOfMoreOrFewerKnotsThanItHolds_IsLeftOutWithItsGroupInADwg(string length, string version)
        {
            string[] lines = Sample("nodes-2018").ToText().Replace("\r", string.Empty).Split('\n');
            // A code line and its value line in turn, from the first node in the directory of the group, a spline, on.
            int at = Array.IndexOf(lines, "AcConstrainedSpline") + 1;

            // The knot tolerance is the first real past it, and the length of the knots follows it.
            while (lines[at].Trim() != "40")
            {
                at += 2;
            }

            Assert.Equal("90", lines[at + 2].Trim());
            lines[at + 3] = length;

            DwgWriter.ToDwg(DxfDatabase.Parse(string.Join("\n", lines)), version, out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut[Group]);
        }

        // One group of a node gone: the DWG the writer made of what was left held other values in its place.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ANodeWithAGroupMissing_IsLeftOutWithItsGroupInADwg(string version)
        {
            var lines = Sample("nodes-2010").ToText().Replace("\r", string.Empty).Split('\n').ToList();
            int at = lines.IndexOf("AcConstrainedRigidSet");

            while (lines[at + 1].Trim() != "290")
            {
                at++;
            }

            lines.RemoveRange(at + 1, 2);

            DwgWriter.ToDwg(DxfDatabase.Parse(string.Join("\n", lines)), version, out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut[Group]);
        }

        // The network of model space stays, with what else it lists, when one of its groups cannot be written: it was left
        // out whole, and every constraint, variable and array of the drawing with it.
        [Fact]
        public void AGroupLeftOutOfADwg_DoesNotTakeTheNetworkWithIt()
        {
            string text = Sample("nodes-2018").ToText().Replace("AcG2SmoothConstraint", "AcNormalConstraint");

            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(text), "AC1032", out IDictionary<string, int> leftOut);

            Assert.DoesNotContain("ACDBASSOCNETWORK", leftOut.Keys);
            Assert.NotEmpty(Records(DwgReader.Open(new MemoryStream(dwg)).ToText(), "ACDBASSOCNETWORK"));
        }

        [Fact]
        public void AGroupLeftOutOfASave_StaysInTheDrawing()
        {
            DxfDatabase drawing = DxfDatabase.Parse(
                Sample("nodes-2018").ToText().Replace("AcG2SmoothConstraint", "AcNormalConstraint")
            );
            string before = drawing.ToText();

            drawing.Save(new MemoryStream(), "AC1024");
            DwgWriter.ToDwg(drawing, "AC1032", out IDictionary<string, int> first);
            DwgWriter.ToDwg(drawing, "AC1032", out IDictionary<string, int> second);

            Assert.Equal(before, drawing.ToText());
            Assert.Equal(1, first[Group]);
            Assert.Equal(first, second);
        }

        // The geometry dependencies of a text, each from its first subclass on as one string, in order.
        private static List<string> Dependencies(string text) =>
            Records(text, "ACDBASSOCGEOMDEPENDENCY")
                .Select(record => string.Join(" ", record.Select(g => g.Code + ":" + g.Value)))
                .OrderBy(record => record, StringComparer.Ordinal)
                .ToList();

        // The groups of each constraint group of a text, from the subclass of its action on.
        private static List<(int Code, string Value)> Groups(string text) =>
            Records(text, Group).SelectMany(record => record).ToList();

        // The groups of each record of a type, from its first subclass marker on.
        private static List<List<(int Code, string Value)>> Records(string text, string type)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            var found = new List<List<(int, string)>>();
            List<(int, string)> record = null;
            bool wanted = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);

                if (code == 0)
                {
                    wanted = lines[i + 1] == type;
                    record = null;
                }

                if (wanted && record == null && code == 100)
                {
                    found.Add(record = new List<(int, string)>());
                }

                record?.Add((code, lines[i + 1].Trim()));
            }

            return found;
        }

        // Code for code and value for value, a real by its number.
        private static void Same(List<(int Code, string Value)> wanted, List<(int Code, string Value)> found)
        {
            Assert.NotEmpty(wanted);
            Assert.Equal(wanted.Select(g => g.Code), found.Select(g => g.Code));

            for (int i = 0; i < wanted.Count; i++)
            {
                if (wanted[i].Code >= 10 && wanted[i].Code < 60)
                {
                    double value = double.Parse(wanted[i].Value, CultureInfo.InvariantCulture);
                    double back = double.Parse(found[i].Value, CultureInfo.InvariantCulture);
                    Assert.True(Math.Abs(value - back) <= 1E-9, i + ": " + value + " and " + back);
                }
                else
                {
                    Assert.Equal(wanted[i].Value, found[i].Value);
                }
            }
        }

        private static DxfDatabase Sample(string name)
        {
            using (var text = new MemoryStream(Bytes(name + ".dxf.gz")))
            {
                return DxfDatabase.Open(text);
            }
        }

        private static byte[] Bytes(string name)
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintNodesTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints." + name, StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                return copy.ToArray();
            }
        }
    }
}
