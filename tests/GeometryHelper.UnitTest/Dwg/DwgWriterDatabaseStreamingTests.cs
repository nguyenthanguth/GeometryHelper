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

        [Theory]
        [InlineData("curves_AC1032", "AC1032", "755DE05F4BA8773A9E0932C326CC5514FB224EFD8684D0599BC5E639B222DBEC")]
        [InlineData("curves_AC1032", "AC1024", "0CD8DB56F01DD31F1DB8B2EE5A676E308E35B7570A2B0DE0F0C5D5D0A5F0C155")]
        [InlineData("curves_AC1032", "AC1018", "5E19258B5456851FF5E1757552079FE34BE47B7347D6A750A63E203B70D0859E")]
        [InlineData("curves_AC1032", "AC1015", "451B8461E11B69562616E387035F6D9D99D27A034B842A826630E111ED7B2B32")]
        [InlineData("blocks_AC1024", "AC1032", "510AF4A15E7F74A5CE74E5D1743227749FE65093CA58CEF5C2D84CE5D0CAC5D3")]
        [InlineData("blocks_AC1024", "AC1024", "09589BC7EEADF66E1B9BB2D33633A6AEFFE829B7628F22B2DDACDD9BAE6B11D2")]
        [InlineData("acis_AC1018", "AC1032", "9095069B5D674E38F80FD4FB67565C436236DE1E1757E3DA491283CFD0E0211F")]
        [InlineData("acis_AC1018", "AC1018", "145189AC9786C00630C84F9EE9F0AB9D5053353944DD0FBAC0CB980985C7A807")]
        [InlineData("hatch_AC1015", "AC1032", "721505CADD9834F75A4814FADB29CA0B2E3114A7A050767FE6FA010E6AFF15FC")]
        [InlineData("hatch_AC1015", "AC1015", "3759FB608FDF55FF46C58446DE6153B8B3108A3E17245B27A5C60430CA415AE6")]
        [InlineData("table_AC1032", "AC1032", "6A6FF25B13FA24DE2596D5272CEF67321D1F50A30EF18F7942D2D755E456D231")]
        [InlineData("table_AC1032", "AC1024", "8249296E34287F7CF5C70C31E872286141CEB6BE447192C47A6CD893F423E845")]
        public void GoldenSha256FromMainF39c2102_MatchesIdentically(
            string name,
            string targetVersion,
            string expectedSha256
        )
        {
            DxfDatabase database = Fixture(name);
            Assert.Equal(expectedSha256, Sha256(DwgWriter.ToDwg(database, targetVersion)));
            Assert.Equal(expectedSha256, Sha256(DwgWriter.ToDwg(database.ToText(), targetVersion)));
        }

        [Theory]
        [InlineData("AC1032", "8299A6523388CE4EAD015B1C0F584CC7497660077384839EEF5E7666489CE777")]
        [InlineData("AC1024", "1C38D095F701DEE3472C19EFB21CECC87657C477526A3CABFBD31F626DFDADA3")]
        [InlineData("AC1018", "DFF0FB80B91527E2E8F533BD75A042EDCCAEB0FD909BA168F65F45412466B449")]
        [InlineData("AC1015", "7C3A0DEEE33EAAAB687201C28B32D6F57FA0346F6A612963A91B59B976A37455")]
        public void EditedCurvesGoldenSha256FromMainF39c2102_MatchesIdentically(
            string targetVersion,
            string expectedSha256
        )
        {
            DxfDatabase database = EditedCurves();
            Assert.Equal(expectedSha256, Sha256(DwgWriter.ToDwg(database, targetVersion)));
            Assert.Equal(expectedSha256, Sha256(DwgWriter.ToDwg(database.ToText(), targetVersion)));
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
