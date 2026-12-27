using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Marks a test that allocates more than 1.1 GB to verify saving past the .NET string length ceiling: skipped in default
    /// runs so parallel test suites do not spike commit memory; set <c>GH_DWG_CEILING_TEST=1</c> to run it.
    /// </summary>
    internal sealed class LargeMemoryCeilingFactAttribute : FactAttribute
    {
        public LargeMemoryCeilingFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("GH_DWG_CEILING_TEST") != "1")
            {
                Skip =
                    "Allocates >1.1 GB to verify saving past the .NET string limit: set GH_DWG_CEILING_TEST=1 to run it.";
            }
            else if (!Environment.Is64BitProcess)
            {
                Skip = "Requires a 64-bit process to allocate >1.1 GB.";
            }
        }
    }

    /// <summary>
    /// Writing a <see cref="DxfDatabase"/> as a DWG without building a whole-drawing DXF string:
    /// pins output bytes against golden SHA-256 hashes captured from main f39c2102, verifies text-path vs database-path
    /// equivalence across all fixtures and versions, and (when <c>GH_DWG_CEILING_TEST=1</c> is set) verifies saving past the
    /// .NET string length ceiling (~1.07 G characters).
    /// </summary>
    public class DwgWriterDatabaseStreamingTests
    {
        private static DxfDatabase Fixture(string name) =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name), false));

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
            }
        }

        /// <summary>
        /// The library version the pinned hashes were captured with. The writer puts its version in the AcDb:AppInfo
        /// section, so the hashes are computed with that version fixed, not the one built.
        /// </summary>
        private const string PinnedVersion = "13.17.3.0";

        private static string PinnedSha256(DxfDatabase database, string targetVersion, bool throughText)
        {
            string before = DwgFileWriter.AppVersionOverride;
            DwgFileWriter.AppVersionOverride = PinnedVersion;
            try
            {
                return Sha256(
                    throughText
                        ? DwgWriter.ToDwg(database.ToText(), targetVersion)
                        : DwgWriter.ToDwg(database, targetVersion)
                );
            }
            finally
            {
                DwgFileWriter.AppVersionOverride = before;
            }
        }

        private static DxfDatabase EditedCurves()
        {
            DxfDatabase database = Fixture("curves_AC1032");
            DxfEntity first = database.ModelSpace.First();
            first.Erase();
            database.LayerTable.Add(new DxfLayerTableRecord { Name = "ADDED_LAYER", ColorIndex = 3 });
            database.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(-10, 5, 0), new GeoPoint3(250, 120, 0)) { Layer = "ADDED_LAYER" }
            );
            database.ModelSpace.AppendEntity(
                new DxfCircle(new GeoPoint3(50, 60, 0), new GeoVector3(0, 0, 1), 15.5) { Layer = "ADDED_LAYER" }
            );
            database.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(5, 5, 0),
                    TextHeight = 3.5,
                    Contents = "Edited note",
                    Layer = "ADDED_LAYER",
                }
            );
            return database;
        }

        // R2004+ hashes updated after AcDb:AppInfo page grew from 384 to 512 bytes so its XML fits in one contiguous
        // page (audit15 #23); all other sections and all AC1015 hashes remain identical to main f39c2102.
        // The files of AC1032 name the maintenance release 174 at 0x3C and 0x40 of their header, as AutoCAD 2021 writes it:
        // with those eight bytes nought the old hashes came out.
        // The files written in a version other than the source's keep "Extend leaders to text" of the multileader style
        // Standard, which they lost: AutoCAD 2021 reads 298 of 1 from each of them, from its own SAVEAS and from the source,
        // and read 0 from the files of the old hashes.
        // The AC1015 files keep the header variables R2000 has no place for as DICTIONARYVARs (G26): AutoCAD 2021 reads
        // HIDETEXT, DIMASSOC, PSOLWIDTH and the others of the new file as of the source, and its AUDIT finds nothing.
        [Theory]
        [InlineData("curves_AC1032", "AC1032", "262FB27A22B7F8C92A771CC14A148EF37A1BA1D9D1D6372FA95EFC284A1B3BD8")]
        [InlineData("curves_AC1032", "AC1024", "30D542C064ADE8FB3FEE0F1498CC28C05852576A1F3DF3EA04D2C43B945BE377")]
        [InlineData("curves_AC1032", "AC1018", "049CD05508C82795C660AAE82290C92EA349E1DB28248202482689F3EE6C087F")]
        [InlineData("curves_AC1032", "AC1015", "646D822FB6CF3684301EF4055EA91662D02CC0654DE3F459F8C28D01189913D8")]
        [InlineData("blocks_AC1024", "AC1032", "5C5BDF46AF97A540B455F0F9F6E5C712AC8A351169212D82C492549D327120EB")]
        [InlineData("blocks_AC1024", "AC1024", "E49AFF18436C0D98F50D66A31A7B0D665129C115FC97B21A313F690E163628E4")]
        [InlineData("acis_AC1018", "AC1032", "FFA8AB230429CA70DA4C96842A188FC8AFD70D1D74515B0299D0E1661F382B0C")]
        [InlineData("acis_AC1018", "AC1018", "755301C2BDFC5F7F37655F1A20F3D72D7E3C21B50448B6ABF570095D0AE8A6A7")]
        [InlineData("hatch_AC1015", "AC1032", "3307E821C01CD8841231CB8D1170E72E47DA430F70F0B7CD8EB0F5F07DC0E6D4")]
        [InlineData("hatch_AC1015", "AC1015", "3759FB608FDF55FF46C58446DE6153B8B3108A3E17245B27A5C60430CA415AE6")]
        [InlineData("table_AC1032", "AC1032", "A176AA9BA1C6491AD0B09D8CEA736644EE3DD3490E25B6D496C40F5047B60040")]
        [InlineData("table_AC1032", "AC1024", "46BEEAC81A607804FF4D4A1016C1617BCC8E72EF43C4E28C005896CF171F29FE")]
        public void GoldenSha256_MatchesIdentically(string name, string targetVersion, string expectedSha256)
        {
            DxfDatabase database = Fixture(name);
            Assert.Equal(expectedSha256, PinnedSha256(database, targetVersion, false));
            Assert.Equal(expectedSha256, PinnedSha256(database, targetVersion, true));
        }

        // The MTEXT of the edit has no group 72, which the DWG writer now gives the 5 AutoCAD reads it as, where it gave 1: with
        // FlowDirection set to LeftToRight in the edit the old hashes came out.
        [Theory]
        [InlineData("AC1032", "24880CC10830EDE1C6056272D15031D1F3EE153852C0D1CC01FA26719FC6DB6F")]
        [InlineData("AC1024", "6A478A0BA76FB54E077E2DE96F6FAC18B39401D29673AF3BB6CF9C58EE8A1222")]
        [InlineData("AC1018", "584E99317DAAAFF1DF04FD2A4B0D31AE9541C5280D02DAEF6D8666BB7E369CC3")]
        [InlineData("AC1015", "FDD1ECC1464F01700A0927D34E83DEA142B119E436D59277D67620D7E9BC6862")]
        public void EditedCurvesGoldenSha256_MatchesIdentically(string targetVersion, string expectedSha256)
        {
            DxfDatabase database = EditedCurves();
            Assert.Equal(expectedSha256, PinnedSha256(database, targetVersion, false));
            Assert.Equal(expectedSha256, PinnedSha256(database, targetVersion, true));
        }

        private static void AssertSameDwg(DxfDatabase database, string targetVersion, string templateDescription = null)
        {
            byte[] fromText = DwgWriter.ToDwg(
                database.ToText(),
                targetVersion,
                out IDictionary<string, int> leftFromText,
                null,
                templateDescription
            );
            byte[] fromDb = DwgWriter.ToDwg(
                database,
                targetVersion,
                out IDictionary<string, int> leftFromDb,
                null,
                templateDescription
            );

            Assert.Equal(fromText.Length, fromDb.Length);
            Assert.Equal(fromText, fromDb);
            Assert.Equal(leftFromText, leftFromDb);
        }

        [LargeMemoryCeilingFact]
        public void ADatabasePastTheDotNetStringLimit_StillWritesAValidDwg()
        {
            // Build a valid AC1032 DXF whose ASCII text exceeds the .NET max string length (~1,073,741,791 chars):
            // 1,050 leading 999 comment lines of 1 MiB each (~1.101 G chars) followed by a normal drawing.
            var seed = new DxfDatabase("AC1032");
            seed.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(1, 2, 0), new GeoPoint3(30, 40, 0)));
            seed.ModelSpace.AppendEntity(new DxfCircle(new GeoPoint3(10, 20, 0), new GeoVector3(0, 0, 1), 5.0));

            byte[] baseDxf;

            using (var memory = new MemoryStream())
            {
                seed.Save(memory);
                baseDxf = memory.ToArray();
            }

            const int comments = 1050;
            const int payload = 1024 * 1024;
            byte[] open = Encoding.ASCII.GetBytes("999\r\n");
            byte[] close = Encoding.ASCII.GetBytes("\r\n");
            int stride = open.Length + payload + close.Length;
            int total = checked(comments * stride + baseDxf.Length);
            Assert.True(total > 1_100_000_000, "Expected DXF past 1.1 G chars, got " + total);

            var single = new byte[stride];
            Buffer.BlockCopy(open, 0, single, 0, open.Length);

            for (int i = open.Length; i < open.Length + payload; i++)
            {
                single[i] = (byte)'A';
            }

            Buffer.BlockCopy(close, 0, single, open.Length + payload, close.Length);

            var raw = new byte[total];

            for (int i = 0; i < comments; i++)
            {
                Buffer.BlockCopy(single, 0, raw, i * stride, stride);
            }

            Buffer.BlockCopy(baseDxf, 0, raw, comments * stride, baseDxf.Length);

            DxfDatabase database = DxfDatabase.Open(raw, raw.Length);

            // Confirm ToText() hits the .NET string length ceiling on this drawing.
            Assert.Throws<OutOfMemoryException>(() => database.ToText());

            byte[] dwg;

            using (var output = new MemoryStream())
            {
                DwgWriter.Write(database, output, DwgWriter.DefaultVersion);
                dwg = output.ToArray();
            }

            Assert.Equal("AC1032", DwgContainer.VersionOf(dwg));
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg, false));
            DxfLine line = Assert.Single(back.ModelSpace.OfType<DxfLine>());
            Assert.Equal(1.0, line.StartPoint.X, 9);
            Assert.Equal(30.0, line.EndPoint.X, 9);
            DxfCircle circle = Assert.Single(back.ModelSpace.OfType<DxfCircle>());
            Assert.Equal(5.0, circle.Radius, 9);
        }

        [Theory]
        [InlineData("curves_AC1032", "AC1032")]
        [InlineData("blocks_AC1032", "AC1032")]
        [InlineData("props_AC1032", "AC1032")]
        [InlineData("vports_AC1032", "AC1032")]
        [InlineData("hatch_AC1032", "AC1032")]
        [InlineData("leaders_AC1032", "AC1032")]
        [InlineData("images_AC1032", "AC1032")]
        [InlineData("mline_AC1032", "AC1032")]
        [InlineData("matvis_AC1032", "AC1032")]
        [InlineData("meshes_AC1032", "AC1032")]
        [InlineData("solids_AC1032", "AC1032")]
        [InlineData("acis_AC1032", "AC1032")]
        [InlineData("acis_AC1018", "AC1032")]
        [InlineData("table_AC1032", "AC1032")]
        [InlineData("tlink_AC1032", "AC1032")]
        [InlineData("tcustom_AC1032", "AC1032")]
        [InlineData("views_AC1032", "AC1032")]
        [InlineData("xclip_AC1032", "AC1032")]
        [InlineData("polys", "AC1032")]
        [InlineData("text", "AC1032")]
        [InlineData("later", "AC1032")]
        [InlineData("empty", "AC1032")]
        public void WriterFixturesCoveringEveryEntityKind_ProduceIdenticalDwgBytes(string name, string target)
        {
            AssertSameDwg(Fixture(name), target);
        }

        [Theory]
        [InlineData("curves_AC1032", "AC1027")]
        [InlineData("curves_AC1032", "AC1024")]
        [InlineData("curves_AC1032", "AC1021")]
        [InlineData("curves_AC1032", "AC1018")]
        [InlineData("curves_AC1032", "AC1015")]
        [InlineData("blocks_AC1032", "AC1024")]
        [InlineData("hatch_AC1032", "AC1018")]
        [InlineData("leaders_AC1032", "AC1018")]
        [InlineData("matvis_AC1032", "AC1024")]
        [InlineData("table_AC1032", "AC1024")]
        [InlineData("acis_AC1018", "AC1018")]
        [InlineData("acis_AC1018", "AC1015")]
        [InlineData("curves_AC1018", "AC1024")]
        [InlineData("hatch_AC1015", "AC1015")]
        public void OlderAndCrossVersionTargets_ProduceIdenticalDwgBytes(string name, string target)
        {
            AssertSameDwg(Fixture(name), target);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        [InlineData("AC1018")]
        [InlineData("AC1015")]
        public void EditedDatabase_ProducesIdenticalDwgBytes(string targetVersion)
        {
            AssertSameDwg(EditedCurves(), targetVersion);
        }

        [Fact]
        public void Utf8BomNonAsciiR2004EscapesAndTemplateDescription_ProduceIdenticalDwgBytes()
        {
            // UTF-8 with BOM and non-ASCII text
            var utf8Db = new DxfDatabase("AC1032");
            utf8Db.LayerTable.Add(new DxfLayerTableRecord { Name = "Tầng_1" });
            utf8Db.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(0, 0, 0),
                    TextHeight = 2.5,
                    Contents = "Café tiếng Việt 日本語",
                    Layer = "Tầng_1",
                }
            );
            byte[] utf8Body = Encoding.UTF8.GetBytes(utf8Db.ToText() + "   \r\n");
            var withBom = new byte[3 + utf8Body.Length];
            withBom[0] = 0xEF;
            withBom[1] = 0xBB;
            withBom[2] = 0xBF;
            Buffer.BlockCopy(utf8Body, 0, withBom, 3, utf8Body.Length);
            DxfDatabase bomDb = DxfDatabase.Open(withBom, withBom.Length);

            AssertSameDwg(bomDb, "AC1032", "Metric template description");
            AssertSameDwg(bomDb, "AC1018", "Older template description");

            // R2004 (AC1018) with ANSI_1252 bytes and \U+1EDB escape
            var r2004 = new DxfDatabase("AC1018");
            r2004.LayerTable.Add(new DxfLayerTableRecord { Name = "café_ớ" });
            r2004.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(1, 2, 0),
                    Height = 3.0,
                    TextString = "café ớ",
                    Layer = "café_ớ",
                }
            );
            byte[] r2004Bytes;

            using (var ms = new MemoryStream())
            {
                r2004.Save(ms);
                r2004Bytes = ms.ToArray();
            }

            DxfDatabase r2004Reopened = DxfDatabase.Open(r2004Bytes, r2004Bytes.Length);
            AssertSameDwg(r2004Reopened, "AC1032");
            AssertSameDwg(r2004Reopened, "AC1018");
        }

        [Fact]
        public void LargeGeneratedDatabase_MatchesToTextIdentically_AndReportsMonotonicProgress()
        {
            var database = new DxfDatabase("AC1032");
            database.LayerTable.Add(new DxfLayerTableRecord { Name = "FRAME", ColorIndex = 1 });

            for (int i = 0; i < 4000; i++)
            {
                double x = (i % 100) * 10.0;
                double y = (i / 100) * 10.0;
                database.ModelSpace.AppendEntity(
                    new DxfLine(new GeoPoint3(x, y, 0), new GeoPoint3(x + 8.0, y + 4.0, 0)) { Layer = "FRAME" }
                );

                if ((i & 7) == 0)
                {
                    database.ModelSpace.AppendEntity(
                        new DxfCircle(new GeoPoint3(x + 4.0, y + 2.0, 0), new GeoVector3(0, 0, 1), 1.5)
                    );
                }

                if ((i & 15) == 0)
                {
                    database.ModelSpace.AppendEntity(
                        new DxfDBText
                        {
                            Position = new GeoPoint3(x, y + 5.0, 0),
                            Height = 1.2,
                            TextString = "N" + i,
                        }
                    );
                }
            }

            // Edited state (_slots != null)
            AssertSameDwg(database, "AC1032");
            AssertSameDwg(database, "AC1024");

            // Unedited state (_slots == null) + progress check
            byte[] saved;

            using (var ms = new MemoryStream())
            {
                database.Save(ms);
                saved = ms.ToArray();
            }

            DxfDatabase unedited = DxfDatabase.Open(saved, saved.Length);
            var steps = new List<double>();
            byte[] withProgress = DwgWriter.ToDwg(unedited, "AC1032", out _, new ProgressRecorder(steps));
            byte[] fromText = DwgWriter.ToDwg(unedited.ToText(), "AC1032");

            Assert.Equal(fromText, withProgress);
            Assert.Equal(0.0, steps[0]);
            Assert.Equal(1.0, steps[steps.Count - 1]);
            Assert.InRange(steps.Count, 100, 1001);

            for (int i = 1; i < steps.Count; i++)
            {
                Assert.True(steps[i] > steps[i - 1], "Progress did not grow from " + steps[i - 1] + " to " + steps[i]);
            }

            // Also verify progress on cross-version conversion path
            var convertedSteps = new List<double>();
            byte[] convertedWithProgress = DwgWriter.ToDwg(
                unedited,
                "AC1024",
                out _,
                new ProgressRecorder(convertedSteps)
            );
            Assert.Equal(DwgWriter.ToDwg(unedited.ToText(), "AC1024"), convertedWithProgress);
            Assert.Equal(0.0, convertedSteps[0]);
            Assert.Equal(1.0, convertedSteps[convertedSteps.Count - 1]);

            for (int i = 1; i < convertedSteps.Count; i++)
            {
                Assert.True(
                    convertedSteps[i] > convertedSteps[i - 1],
                    "Converted progress did not grow from " + convertedSteps[i - 1] + " to " + convertedSteps[i]
                );
            }
        }

        private sealed class ProgressRecorder : IProgress<double>
        {
            private readonly List<double> _steps;

            public ProgressRecorder(List<double> steps) => _steps = steps;

            public void Report(double value) => _steps.Add(value);
        }
    }
}
