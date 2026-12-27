using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The history of a 3DSOLID (ACSH_HISTORY_CLASS, ACAD_EVAL_GRAPH and an ACSH_* node a step) is read out of a DWG into the
    /// groups of a DXF, written into a DWG again, and goes with its solid where the solid is copied, moved, erased or saved in
    /// another version.
    /// </summary>
    /// <remarks>
    /// solidhistories_AC1032 is made by AutoCAD 2021: a box turned and moved, a wedge, a cylinder, a frustum, a sphere, a torus, a
    /// pyramid of six sides, an extrusion with a taper, a revolution from 30 degrees, a sweep, a loft along a path, a box less a
    /// cylinder, a box filleted, a box chamfered and a thickened surface joined to a cylinder (a BREP node), 15 solids written
    /// out by -WBLOCK. Its DXF is AutoCAD's DXFOUT of that DWG.
    /// <para>
    /// curvedhistories_AC1032 holds 6 solids of curves kept both ways: an extrusion of a REGION and a sweep along a 3D
    /// polyline, which hold them as ACIS data, a revolution, a loft with two guides, a sweep along an arc to twice its
    /// size and a thickened surface joined to a cylinder. curvedhistoriesmoved_AC1032 is AutoCAD's DXFOUT after SCALE 2 about
    /// the origin, MIRROR3D in the YZ plane and a MOVE of (1000, 2000, 300).
    /// </para>
    /// </remarks>
    public class DwgHistoriesOfSolidsTests
    {
        private const string Sample = "solidhistories_AC1032";
        private const string Curved = "curvedhistories_AC1032";

        [Fact]
        public void AHistoryInADwg_IsReadAsAutoCadWritesItInDxf()
        {
            AssertHistories(Records(Unpacked(Sample + ".dxf")), Records(Text(Open())));
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ADwgReadAndWritten_KeepsTheHistoryOfEverySolid(string version)
        {
            DxfDatabase written = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(Open(), version)));

            Dictionary<string, List<(int Code, string Value)>> expected = Records(Unpacked(Sample + ".dxf"));

            // The closed loft along a path has no form in the bits of R2007: that solid is left out, as before, and its
            // history with it.
            if (version == "AC1021")
            {
                string loft = expected.Single(r => r.Value[0].Value == "ACSH_LOFT_CLASS").Key;
                string graph = expected[loft].First(g => g.Code == 330 && g.Value != "0").Value;
                string history = expected[graph].First(g => g.Code == 330 && g.Value != "0").Value;
                expected.Remove(loft);
                expected.Remove(graph);
                expected.Remove(history);
            }

            AssertHistories(expected, Records(Text(written)));
        }

        [Fact]
        public void AHistoryInADxf_IsWrittenIntoADwg()
        {
            DxfDatabase read = DxfDatabase.Parse(Encoding.UTF8.GetString(Unpacked(Sample + ".dxf")));

            DxfDatabase written = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(read, "AC1032")));

            AssertHistories(Records(Unpacked(Sample + ".dxf")), Records(Text(written)));
        }

        [Fact]
        public void ABodyThatCannotBeWritten_TakesTheHistoryOfItsSolidAloneWithIt()
        {
            string[] lines = Encoding.UTF8.GetString(Unpacked(Sample + ".dxf")).Replace("\r\n", "\n").Split('\n');
            bool brep = false;

            // Every line of the SAT of the BREP node made one no body starts with.
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                brep = code == "0" ? lines[i + 1] == "ACSH_BREP_CLASS" : brep;

                if (brep && (code == "1" || code == "3"))
                {
                    lines[i + 1] = "x";
                }
            }

            string text = string.Join("\n", lines);
            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(text), "AC1032");
            Dictionary<string, List<(int Code, string Value)>> written = Records(
                Text(DwgReader.Open(new MemoryStream(dwg)))
            );

            Assert.Equal(15, written.Values.Count(r => r[0].Value == "3DSOLID"));
            Assert.Equal(14, SoundHistories(written));
            Assert.DoesNotContain(written.Values, r => r[0].Value == "ACSH_BREP_CLASS");
        }

        [Fact]
        public void ALoftAlongASpline_LosesItsHistoryGoingAcrossR2013_AndTheOthersStay()
        {
            string text = Encoding.UTF8.GetString(Unpacked(Sample + ".dxf")).Replace("\r\n", "\n");
            int at = text.IndexOf("\nAcDbShLoft\n", StringComparison.Ordinal);
            int path = text.IndexOf("\n 98\n       19\n", at, StringComparison.Ordinal);
            Assert.True(path > at);

            // The type of the path's curve made a spline (36).
            text = text.Substring(0, path) + "\n 98\n       36\n" + text.Substring(path + "\n 98\n       19\n".Length);

            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(text), "AC1024");
            Dictionary<string, List<(int Code, string Value)>> written = Records(
                Text(DwgReader.Open(new MemoryStream(dwg)))
            );

            Assert.DoesNotContain(written.Values, r => r[0].Value == "ACSH_LOFT_CLASS");
            Assert.Equal(14, SoundHistories(written));
        }

        [Theory]
        [InlineData("clone")]
        [InlineData("wblock within")]
        [InlineData("wblock into another")]
        [InlineData("insert a drawing")]
        [InlineData("insert as a block and explode")]
        public void ACopyOfASolid_HasAHistoryOfItsOwn(string way)
        {
            DxfDatabase source = Open();
            List<DxfEntity> solids = Solids(source);
            var target = new DxfDatabase("AC1032");
            int expected = 15;
            DxfDatabase made = target;

            switch (way)
            {
                case "clone":
                    foreach (DxfEntity solid in solids)
                    {
                        source.ModelSpace.AppendEntity(solid.Clone());
                    }

                    made = source;
                    expected = 30;
                    break;
                case "wblock within":
                    source.WblockCloneObjects(solids, source.ModelSpace);
                    made = source;
                    expected = 30;
                    break;
                case "wblock into another":
                    source.WblockCloneObjects(solids, target.ModelSpace);
                    break;
                case "insert a drawing":
                    target.Insert(GeoTransform3.Identity, source, true);
                    break;
                default:
                    DxfBlockTableRecord block = target.Insert("SOLIDS", source, true);
                    var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
                    target.ModelSpace.AppendEntity(reference);

                    foreach (DxfEntity entity in reference.Explode())
                    {
                        target.ModelSpace.AppendEntity(entity);
                    }

                    expected = 30;
                    break;
            }

            Dictionary<string, List<(int Code, string Value)>> records = Records(Text(made));
            Assert.Equal(expected, records.Values.Count(r => r[0].Value == "3DSOLID"));
            Assert.Equal(expected, SoundHistories(records));
            DxfDatabase reread = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(made, "AC1032")));
            Assert.Equal(expected, SoundHistories(Records(Text(reread))));
        }

        [Fact]
        public void AnErasedSolid_TakesItsHistoryWithIt()
        {
            DxfDatabase database = Open();

            foreach (DxfEntity solid in Solids(database).Take(5))
            {
                solid.Erase();
            }

            Dictionary<string, List<(int Code, string Value)>> records = Records(Text(database));
            Assert.Equal(10, SoundHistories(records));
            Assert.Equal(10, records.Values.Count(r => r[0].Value == "ACSH_HISTORY_CLASS"));
        }

        [Fact]
        public void APrimitiveMovedAndScaled_HasItsHistoryMovedAsAutoCadMovesIt()
        {
            DxfDatabase database = Open();
            DxfEntity box = Solids(database)[0];
            List<(int Code, string Value)> before = Node(Records(Text(database)), box.Handle);

            box.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 200, 300)));
            box.TransformBy(GeoTransform3.Scaling(2.0));
            List<(int Code, string Value)> after = Node(Records(Text(database)), box.Handle);

            // The box is turned 30 degrees about Z: the turn stays, the place is twice as far, the lengths twice as long.
            Assert.Equal(Number(before, 40), Number(after, 40), 9);
            Assert.Equal(Number(before, 41), Number(after, 41), 9);
            Assert.Equal((Number(before, 43) + 100) * 2, Number(after, 43), 9);
            Assert.Equal((Number(before, 47) + 200) * 2, Number(after, 47), 9);
            Assert.Equal((Number(before, 51) + (300 * 180 / Math.PI)) * 2, Number(after, 51), 7);
            Assert.Equal(new[] { "20.0", "40.0", "60.0" }, after.Skip(after.Count - 3).Select(g => Short(g.Value)));
        }

        [Fact]
        public void ACloneMovedBeforeItIsAdded_HasItsHistoryMoved_AndTheOtherCloneDoesNot()
        {
            DxfDatabase database = Open();
            DxfEntity box = Solids(database)[0];
            DxfEntity first = box.Clone();
            DxfEntity second = first.Clone();
            double x = Number(Node(Records(Text(database)), box.Handle), 43);

            second.TransformBy(GeoTransform3.Translation(new GeoVector3(1000, 0, 0)));
            database.ModelSpace.AppendEntity(first);
            database.ModelSpace.AppendEntity(second);
            Dictionary<string, List<(int Code, string Value)>> records = Records(Text(database));

            Assert.Equal(x, Number(Node(records, box.Handle), 43), 9);
            Assert.Equal(x, Number(Node(records, first.Handle), 43), 9);
            Assert.Equal(x + 1000, Number(Node(records, second.Handle), 43), 9);
        }

        [Fact]
        public void ACurveKeptAsAcisData_IsReadAsAutoCadWritesItInDxf()
        {
            var expected = Records(Unpacked(Curved + ".dxf"));

            AssertHistories(expected, Records(Text(Open(Curved))), 18);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void AHistoryOfCurves_IsWrittenIntoADwgAndReadAgain(string version)
        {
            DxfDatabase written = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(Open(Curved), version)));

            AssertHistories(Records(Unpacked(Curved + ".dxf")), Records(Text(written)), 18);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AHistoryOfCurves_IsMovedAsAutoCadMovesIt(bool ofADxf)
        {
            DxfDatabase database = ofADxf
                ? DxfDatabase.Parse(Encoding.UTF8.GetString(Unpacked(Curved + ".dxf")))
                : Open(Curved);

            foreach (DxfEntity solid in Solids(database))
            {
                solid.TransformBy(GeoTransform3.Scaling(2.0));
                solid.TransformBy(GeoTransform3.Mirror(GeoPlane3.YZ));
                solid.TransformBy(GeoTransform3.Translation(new GeoVector3(1000, 2000, 300)));
            }

            var expected = Records(Unpacked("curvedhistoriesmoved_AC1032.dxf"));

            AssertHistories(expected, Records(Text(database)), 18);
            DxfDatabase reread = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(database, "AC1032")));
            AssertHistories(expected, Records(Text(reread)), 18);
        }

        [Fact]
        public void AHistoryThatCannotBeMoved_IsTakenOut_AndNothingIsLeftBehind()
        {
            string text = Encoding.UTF8.GetString(Unpacked(Curved + ".dxf")).Replace("\r\n", "\n");
            int at = text.IndexOf("\nAcDbShRevolve\n", StringComparison.Ordinal);
            int profile = text.IndexOf("\n 92\n       77\n", at, StringComparison.Ordinal);
            Assert.True(at > 0 && profile > at);

            // The type of the profile's curve made one the library does not read.
            text =
                text.Substring(0, profile)
                + "\n 92\n       99\n"
                + text.Substring(profile + "\n 92\n       77\n".Length);
            DxfDatabase database = DxfDatabase.Parse(text);

            foreach (DxfEntity solid in Solids(database))
            {
                solid.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 0, 0)));
            }

            var records = Records(Text(database));

            Assert.DoesNotContain(records.Values, r => r[0].Value == "ACSH_REVOLVE_CLASS");
            Assert.Equal(5, records.Values.Count(r => r[0].Value == "ACSH_HISTORY_CLASS"));
            Assert.Equal(5, records.Values.Count(r => r[0].Value == "ACAD_EVALUATION_GRAPH"));
            Assert.Equal(5, SoundHistories(records));
        }

        [Fact]
        public void ADamagedNumberInAPrimitive_TakesItsHistoryOut_AndTheSolidIsMoved()
        {
            string text = Encoding.UTF8.GetString(Unpacked(Sample + ".dxf")).Replace("\r\n", "\n");
            int at = text.IndexOf("\n100\nAcDbShBox\n", StringComparison.Ordinal);
            int place = text.LastIndexOf("\n 40\n", at, StringComparison.Ordinal) + "\n 40\n".Length;
            text = text.Substring(0, place) + "x" + text.Substring(text.IndexOf('\n', place));
            DxfDatabase database = DxfDatabase.Parse(text);

            foreach (DxfEntity solid in Solids(database))
            {
                solid.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 0, 0)));
            }

            var records = Records(Text(database));

            Assert.Equal(14, records.Values.Count(r => r[0].Value == "ACSH_HISTORY_CLASS"));
            Assert.Equal(14, SoundHistories(records));
        }

        [Fact]
        public void ANodeOfATypeThatIsNone_IsCopiedWithoutItsHistory()
        {
            string text = Encoding
                .UTF8.GetString(Unpacked(Sample + ".dxf"))
                .Replace("\r\n", "\n")
                .Replace("\n  0\nACSH_WEDGE_CLASS\n", "\n  0\nACSH_W\n");
            DxfDatabase database = DxfDatabase.Parse(text);

            foreach (DxfEntity solid in Solids(database))
            {
                database.ModelSpace.AppendEntity(solid.Clone());
            }

            var records = Records(Text(database));

            Assert.Equal(30, records.Values.Count(r => r[0].Value == "3DSOLID"));
            Assert.Equal(29, records.Values.Count(r => r[0].Value == "ACSH_HISTORY_CLASS"));
        }

        private static string Short(string value) =>
            double.Parse(value, CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture);

        // The groups of the node of the first step of the history of a solid, from its type to its last length.
        private static List<(int Code, string Value)> Node(
            Dictionary<string, List<(int Code, string Value)>> records,
            string solid
        )
        {
            string history = records[solid].First(g => g.Code == 350).Value;
            string graph = records[history].First(g => g.Code == 360).Value;
            return records[records[graph].First(g => g.Code == 360).Value];
        }

        private static double Number(List<(int Code, string Value)> node, int code) =>
            double.Parse(node.First(g => g.Code == code).Value, CultureInfo.InvariantCulture);

        private static List<DxfEntity> Solids(DxfDatabase database) =>
            database.ModelSpace.Where(e => e is DxfUnknownEntity u && u.DxfName == "3DSOLID").ToList();

        // The solids whose history, its graph and every node of it are there, each owned as AutoCAD owns it, and no record of a
        // history that no solid reaches.
        private static int SoundHistories(Dictionary<string, List<(int Code, string Value)>> records)
        {
            var reached = new HashSet<string>();
            int sound = 0;

            foreach (
                KeyValuePair<string, List<(int Code, string Value)>> solid in records.Where(r =>
                    r.Value[0].Value == "3DSOLID"
                )
            )
            {
                string history = solid.Value.FirstOrDefault(g => g.Code == 350).Value;

                if (history == null || history == "0")
                {
                    continue;
                }

                Assert.Equal("ACSH_HISTORY_CLASS", records[history][0].Value);
                Assert.Contains(records[history], g => g.Code == 330 && g.Value == solid.Key);
                string graph = records[history].First(g => g.Code == 360).Value;
                Assert.Equal("ACAD_EVALUATION_GRAPH", records[graph][0].Value);
                reached.Add(history);
                reached.Add(graph);

                foreach ((int _, string node) in records[graph].Where(g => g.Code == 360))
                {
                    Assert.StartsWith("ACSH_", records[node][0].Value);
                    reached.Add(node);
                }

                sound++;
            }

            Assert.DoesNotContain(records, r =>
                (
                    r.Value[0].Value.StartsWith("ACSH_", StringComparison.Ordinal)
                    || r.Value[0].Value == "ACAD_EVALUATION_GRAPH"
                ) && !reached.Contains(r.Key)
            );
            return sound;
        }

        // Every record of the histories group for group, numbers within 1E-9 of their size: AutoCAD writes 16 figures. The
        // lines of the SAT of a node are those of the data's own version, which AutoCAD raises to its kernel's as it writes
        // (a field more in some records), and are left out here; the histories of a drawing of R2010, where nothing is
        // raised, were measured equal line for line.
        private static void AssertHistories(
            Dictionary<string, List<(int Code, string Value)>> expected,
            Dictionary<string, List<(int Code, string Value)>> found,
            int least = 48
        )
        {
            string[] handles = expected
                .Where(r =>
                    r.Value[0].Value.StartsWith("ACSH_", StringComparison.Ordinal)
                    || r.Value[0].Value == "ACAD_EVALUATION_GRAPH"
                )
                .Select(r => r.Key)
                .OrderBy(h => h, StringComparer.Ordinal)
                .ToArray();
            Assert.True(handles.Length >= least, handles.Length.ToString(CultureInfo.InvariantCulture));

            foreach (string handle in handles)
            {
                Assert.True(found.ContainsKey(handle), "no record " + handle + " " + expected[handle][0].Value);
                List<(int Code, string Value)> one = expected[handle];
                List<(int Code, string Value)> other = found[handle];
                // AutoCAD writes the SAT of a moved body in lines of its own.
                if (one.Any(g => g.Code == 1))
                {
                    one = one.Where(g => g.Code != 1 && g.Code != 3).ToList();
                    other = other.Where(g => g.Code != 1 && g.Code != 3).ToList();
                }

                one = Readable(one);
                other = Readable(other);
                Assert.Equal(one.Count, other.Count);

                for (int i = 0; i < one.Count; i++)
                {
                    Assert.Equal(one[i].Code, other[i].Code);

                    if (one[i].Code >= 10 && one[i].Code < 60)
                    {
                        double a = double.Parse(one[i].Value, CultureInfo.InvariantCulture);
                        double b = double.Parse(other[i].Value, CultureInfo.InvariantCulture);
                        Assert.True(
                            Math.Abs(a - b) <= 1E-9 * Math.Max(1, Math.Abs(a)),
                            handle + " " + one[i].Code + " " + a + " " + b
                        );
                    }
                    else
                    {
                        Assert.True(
                            one[i].Value == other[i].Value,
                            handle
                                + " "
                                + one[0].Value
                                + " "
                                + one[i].Code
                                + ": "
                                + one[i].Value
                                + " / "
                                + other[i].Value
                        );
                    }
                }
            }
        }

        // The groups with the bits of each embedded arc (17), circle (18) and line (19) turned into their numbers, under
        // code 10: AutoCAD's own SCALE and MIRROR3D leave a number one off in its last figure, or a nought of 1E-31.
        private static List<(int Code, string Value)> Readable(List<(int Code, string Value)> groups)
        {
            var made = new List<(int Code, string Value)>();

            for (int i = 0; i < groups.Count; i++)
            {
                int numbers =
                    i == 0 || i + 1 >= groups.Count || groups[i + 1].Code != 310 ? 0
                    : groups[i - 1].Value == "18" ? 7
                    : groups[i - 1].Value == "17" || groups[i - 1].Value == "19" ? 9
                    : 0;

                if (numbers == 0)
                {
                    made.Add(groups[i]);
                    continue;
                }

                var hex = new StringBuilder();

                while (i + 1 < groups.Count && groups[i + 1].Code == 310)
                {
                    hex.Append(groups[++i].Value);
                }

                byte[] data = Enumerable
                    .Range(0, hex.Length / 2)
                    .Select(k =>
                        byte.Parse(hex.ToString(2 * k, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    )
                    .ToArray();
                var bits = new DwgBitReader(data);
                made.AddRange(
                    Enumerable
                        .Range(0, numbers)
                        .Select(_ => (10, bits.BitDouble().ToString("R", CultureInfo.InvariantCulture)))
                );
            }

            return made;
        }

        // The records of a DXF by handle, each its groups from its type, the values trimmed.
        private static Dictionary<string, List<(int Code, string Value)>> Records(byte[] dxf) =>
            Records(Encoding.UTF8.GetString(dxf));

        private static Dictionary<string, List<(int Code, string Value)>> Records(string dxf)
        {
            string[] lines = dxf.Split('\n');
            var records = new Dictionary<string, List<(int, string)>>(StringComparer.OrdinalIgnoreCase);
            var record = new List<(int Code, string Value)>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);
                string value = lines[i + 1].Trim();

                if (code == 0)
                {
                    record = new List<(int, string)>();
                }
                else if (code == 5 && record.Count > 0 && !records.ContainsKey(value))
                {
                    records.Add(value, record);
                }

                record.Add((code, value));
            }

            return records;
        }

        private static string Text(DxfDatabase database)
        {
            using (var memory = new MemoryStream())
            {
                database.Save(memory);
                return Encoding.UTF8.GetString(memory.ToArray());
            }
        }

        private static DxfDatabase Open(string sample = Sample) =>
            DwgReader.Open(new MemoryStream(Unpacked(sample + ".dwg")));

        private static byte[] Unpacked(string name)
        {
            using (
                Stream packed = typeof(DwgHistoriesOfSolidsTests).Assembly.GetManifestResourceStream(
                    "GeometryHelper.UnitTest.Dwg.Data." + name + ".gz"
                )
            )
            using (var unpacked = new MemoryStream())
            {
                new GZipStream(packed, CompressionMode.Decompress).CopyTo(unpacked);
                return unpacked.ToArray();
            }
        }
    }
}
