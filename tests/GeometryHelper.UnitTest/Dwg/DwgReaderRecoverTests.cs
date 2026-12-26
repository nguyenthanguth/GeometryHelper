using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A damaged DWG recovered as AutoCAD's RECOVER does it: what can be read of it, with a report of what was found, where
    /// <see cref="DwgReader.Open(Stream)"/> refuses the file. The files are made of a drawing built in code, written in each
    /// version and then damaged.
    /// </summary>
    public class DwgReaderRecoverTests
    {
        private const int Lines = 1500;

        public static TheoryData<string> Versions =>
            new TheoryData<string> { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        private static readonly Dictionary<string, byte[]> Made = new Dictionary<string, byte[]>();

        // 1500 lines on the layer WALLS, a block BOLT of a circle inserted twice, and a text: 1503 entities.
        private static byte[] Drawing(string version)
        {
            lock (Made)
            {
                if (!Made.TryGetValue(version, out byte[] file))
                {
                    var database = new DxfDatabase("AC1032");
                    database.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS" });
                    var bolt = new DxfBlockTableRecord { Name = "BOLT" };
                    database.BlockTable.Add(bolt);
                    bolt.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 8));

                    for (int i = 0; i < Lines; i++)
                    {
                        var line = new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10 + (i % 7), 0));
                        line.Layer = "WALLS";
                        database.ModelSpace.AppendEntity(line);
                    }

                    database.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(10, 50, 0), bolt));
                    database.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(40, 50, 0), bolt));
                    database.ModelSpace.AppendEntity(
                        new DxfDBText
                        {
                            Position = new GeoPoint3(0, 80, 0),
                            Height = 5,
                            TextString = "Kept",
                        }
                    );
                    Made[version] = file = DwgWriter.ToDwg(database, version);
                }

                return (byte[])file.Clone();
            }
        }

        private static DxfDatabase Recover(byte[] file, out DxfRepairReport report) =>
            DwgReader.Recover(new MemoryStream(file, false), out report);

        private static string Said(DxfRepairReport report) =>
            string.Join(Environment.NewLine, report.Repairs.Take(20).Select(r => r.Kind + ": " + r.Message));

        private static void HasEverything(DxfDatabase database)
        {
            Assert.Equal(Lines, database.ModelSpace.OfType<DxfLine>().Count());
            Assert.Equal(2, database.ModelSpace.OfType<DxfBlockReference>().Count());
            Assert.Equal("Kept", database.ModelSpace.OfType<DxfDBText>().Single().TextString);
            Assert.Single(database.BlockTable["BOLT"].OfType<DxfCircle>());
            Assert.True(database.LayerTable.Has("WALLS"));
        }

        // A drawing of R2000, whose objects stand in the file as they are: a block, a 3D polyline and a line with extended
        // data of the application G18APP.
        private static byte[] Small()
        {
            var database = new DxfDatabase("AC1032");
            var bolt = new DxfBlockTableRecord { Name = "BOLT" };
            database.BlockTable.Add(bolt);
            bolt.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 8));
            database.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(10, 50, 0), bolt));
            database.ModelSpace.AppendEntity(
                new DxfPolyline3d(
                    DxfPoly3dType.SimplePoly,
                    new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 5) },
                    false
                )
            );
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0));
            database.ModelSpace.AppendEntity(line);
            line.XData = new[] { new DxfTypedValue(1001, "G18APP"), new DxfTypedValue(1000, "kept") };
            return DwgWriter.ToDwg(database, "AC1015");
        }

        private static string Saved(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            return Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
        }

        // The records of a DXF text, each the pairs of code and value from its group 0 to the next.
        private static List<List<(string Code, string Value)>> Records(string dxf)
        {
            var records = new List<List<(string, string)>>();
            string[] lines = dxf.Split('\n');

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0" || records.Count == 0)
                {
                    records.Add(new List<(string, string)>());
                }

                records[records.Count - 1].Add((lines[i].Trim(), lines[i + 1]));
            }

            return records;
        }

        // The handle (group 5 or 105) of the first record of the type that names itself so, counted from the record after.
        private static ulong HandleOf(string dxf, string type, string name, int after = 0)
        {
            List<List<(string Code, string Value)>> records = Records(dxf);
            int at = records.FindIndex(r => r[0].Value == type && (name == null || r.Contains(("2", name))));
            (string Code, string Value) handle = records[at + after].First(g => g.Code == "5" || g.Code == "105");
            return Convert.ToUInt64(handle.Value, 16);
        }

        // Breaks one object of a file of R2000: a byte inside it, so that its check sum is wrong.
        private static void Break(byte[] file, ulong handle)
        {
            long at = DwgContainer.Read(file).ObjectMap.First(entry => entry.Key == handle).Value;
            file[at + 6] ^= 0x5A;
        }

        [Fact]
        public void TheBlockOfAnInsertLost_TheInsertIsLeftOutAndNamed()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));
            Break(file, HandleOf(sound, "BLOCK_RECORD", "BOLT"));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Empty(database.ModelSpace.OfType<DxfBlockReference>());
            Assert.Single(database.ModelSpace.OfType<DxfLine>());
            Assert.Contains(report.Repairs, r => r.ObjectType == "INSERT" && r.Message.Contains("block is lost"));
        }

        [Fact]
        public void TheTableOfDimensionStylesLost_ItIsMadeAnewWithItsSubclass()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));
            Break(file, HandleOf(sound, "TABLE", "DIMSTYLE"));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.True(report.CountOf(DxfRepairKind.Rebuilt) > 0, Said(report));
            Assert.Contains("\nAcDbDimStyleTable\n", Saved(database));
        }

        [Fact]
        public void TheEndOfABlockLost_ItIsMadeAnewWithItsSubclass()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));
            int after = Records(sound).FindIndex(r => r[0].Value == "BLOCK" && r.Contains(("2", "BOLT")));
            int end = Records(sound).FindIndex(after, r => r[0].Value == "ENDBLK");
            ulong handle = Convert.ToUInt64(Records(sound)[end].First(g => g.Code == "5").Value, 16);
            Break(file, handle);

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.True(report.CountOf(DxfRepairKind.Rebuilt) > 0, Said(report));
            Assert.All(Records(Saved(database)).Where(r => r[0].Value == "ENDBLK"), r =>
                Assert.Contains(("100", "AcDbBlockEnd"), r)
            );
        }

        [Fact]
        public void TheVerticesOfAPolylineLost_ThePolylineIsLeftOutAndNamed()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));

            foreach (var vertex in Records(sound).Where(r => r[0].Value == "VERTEX"))
            {
                Break(file, Convert.ToUInt64(vertex.First(g => g.Code == "5").Value, 16));
            }

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Empty(database.ModelSpace.OfType<DxfPolyline3d>());
            Assert.Contains(report.Repairs, r => r.ObjectType == "POLYLINE" && r.Message.Contains("vertices are lost"));
        }

        [Fact]
        public void AnApplicationLost_ItsExtendedDataIsLeftOutAndSaid()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));
            Break(file, HandleOf(sound, "APPID", "G18APP"));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Empty(database.ModelSpace.OfType<DxfLine>().Single().XData);
            Assert.Contains("lost applications", Said(report));
        }

        [Theory]
        [InlineData("LAYER", "WALLS", "layer")]
        [InlineData("STYLE", "NOTES", "text style")]
        [InlineData("LTYPE", "DASHES", "linetype")]
        public void ARecordThatGivesAnEntityItsLooksLost_TheChangeIsSaid(string table, string name, string what)
        {
            var made = new DxfDatabase("AC1032");
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS" });
            made.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "DASHES" });
            made.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "NOTES" });
            made.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 0, 0),
                    Height = 5,
                    TextString = "Kept",
                    Layer = "WALLS",
                    Linetype = "DASHES",
                    TextStyleName = "NOTES",
                }
            );
            byte[] file = DwgWriter.ToDwg(made, "AC1015");
            ulong handle = HandleOf(Saved(DwgReader.Open(new MemoryStream(file))), table, name);
            Break(file, handle);

            Recover(file, out DxfRepairReport report);

            string said = "The " + what + " " + handle.ToString("X") + " is lost; the one object that had it has ";
            Assert.Contains(report.Repairs, r => r.Message.StartsWith(said, StringComparison.Ordinal));
        }

        [Fact]
        public void PartOfTheDataOfADynamicBlockLost_AllThatLeanedOnItIsNamed()
        {
            var made = new DxfDatabase("AC1024");
            var bar = new DxfBlockTableRecord { Name = "BAR" };
            made.BlockTable.Add(bar);
            var side = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            bar.AppendEntity(side);
            DxfBlockLinearParameter length = bar.AddLinearParameter(
                "Length",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );
            bar.AddStretchAction(length, new GeoPoint2(90, -5), new GeoPoint2(110, 5), new DxfEntity[] { side });
            made.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(10, 50, 0), bar));
            byte[] file = DwgWriter.ToDwg(made, "AC1015");
            var sound = Records(Saved(DwgReader.Open(new MemoryStream(file))));
            string HandleOfKind(string type) => sound.First(r => r[0].Value == type).First(g => g.Code == "5").Value;
            string graph = HandleOfKind("ACAD_EVALUATION_GRAPH").Trim();
            Break(file, Convert.ToUInt64(HandleOfKind("BLOCKSTRETCHACTION").Trim(), 16));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.DoesNotContain(Records(Saved(database)), r => r[0].Value == "ACAD_EVALUATION_GRAPH");
            Assert.Contains(report.Repairs, r => r.Handle == graph && r.Kind == DxfRepairKind.LostData);
        }

        // Rubbish after the end of a file may hold whole objects, as what is left on a disk of an older file does: one whose
        // handle the drawing has not given out yet is none of its objects.
        [Fact]
        public void AnObjectAfterTheEndOfTheFile_OfAHandleNotGivenOut_DoesNotEnterTheDrawing()
        {
            byte[] file = Small();
            DxfDatabase older = DwgReader.Open(new MemoryStream(file));

            for (int i = 0; i < 2000; i++)
            {
                older.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 900, 0), new GeoPoint3(i, 999, 0)));
            }

            byte[] other = DwgWriter.ToDwg(older, "AC1015");
            ulong handle = Convert.ToUInt64(older.ModelSpace.Last().Handle, 16);
            KeyValuePair<ulong, long> last = DwgContainer.Read(other).ObjectMap.Single(entry => entry.Key == handle);
            var head = new DwgBitReader(other, last.Value * 8, other.Length * 8L);
            int size = (int)head.ModularShort();
            int whole = (int)((head.Position / 8) + size + 2 - last.Value);

            // The first entity of model space broken, so that its chain does not say which entities are its own.
            Break(file, Convert.ToUInt64(older.ModelSpace.OfType<DxfBlockReference>().Single().Handle, 16));

            // The object map, which the third locator places, and the locators lost: the objects are walked over.
            Zero(file, BitConverter.ToUInt32(file, 0x19 + 18 + 1), (int)BitConverter.ToUInt32(file, 0x19 + 18 + 5));
            Zero(file, 0x15, 4 + (6 * 9) + 2);
            byte[] longer = file.Concat(other.Skip((int)last.Value).Take(whole)).ToArray();

            DxfDatabase database = Recover(longer, out DxfRepairReport report);

            Assert.True(database.ModelSpace.OfType<DxfLine>().Count() == 1, Said(report));
        }

        // AutoCAD 2007 writes each page with its Reed-Solomon parity, which mends two wrong bytes in each block of 255: a
        // short run of wrong bytes is mended whole wherever it stands.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void WrongBytesInAPageOfR2007_AreMendedByItsParity(int count)
        {
            byte[] sound = Drawing("AC1021");
            int mended = 0;

            for (int at = 0x800; at + count < sound.Length - 0x800; at += 977)
            {
                byte[] file = (byte[])sound.Clone();

                for (int i = 0; i < count; i++)
                {
                    file[at + i] ^= 0x5A;
                }

                DxfDatabase database = Recover(file, out DxfRepairReport report);

                if (report.Count > 0)
                {
                    mended++;
                    Assert.True(report.CountOf(DxfRepairKind.LostData) == 0, at + Environment.NewLine + Said(report));
                    HasEverything(database);
                }
            }

            Assert.True(mended > 0);
        }

        [Fact]
        public void TheHeaderVariablesLost_TheReportSaysTheUnitsMayNotBeTheDrawingsOwn()
        {
            byte[] file = Drawing("AC1015");

            // The first locator of the file header places the header variables.
            Zero(file, BitConverter.ToUInt32(file, 0x19 + 1), (int)BitConverter.ToUInt32(file, 0x19 + 5));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.Contains("INSUNITS", Said(report));
        }

        [Fact]
        public void APlotStylePlaceholderLost_TheLayersThatLoseItAreSaid()
        {
            byte[] file = Small();
            string sound = Saved(DwgReader.Open(new MemoryStream(file)));
            var placeholder = Records(sound).First(r => r[0].Value == "ACDBPLACEHOLDER");
            Break(file, Convert.ToUInt64(placeholder.First(g => g.Code == "5").Value, 16));

            Recover(file, out DxfRepairReport report);

            Assert.Contains("plot style of", Said(report));
        }

        [Fact]
        public void TheCurrentLayerAndStylesLost_TheUsualOnesAreCurrent()
        {
            var made = new DxfDatabase("AC1032");
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "WALLS" });
            made.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "NOTES" });
            made.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "MINE" });
            made.Clayer = "WALLS";
            made.Textstyle = "NOTES";
            made.Dimstyle = "MINE";
            byte[] file = DwgWriter.ToDwg(made, "AC1015");
            string dxf = Saved(DwgReader.Open(new MemoryStream(file)));
            Break(file, HandleOf(dxf, "LAYER", "WALLS"));
            Break(file, HandleOf(dxf, "STYLE", "NOTES"));
            Break(file, HandleOf(dxf, "DIMSTYLE", "MINE"));

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Equal("0", database.Clayer);
            Assert.Equal("Standard", database.Textstyle);
            Assert.Equal("Standard", database.Dimstyle);
        }

        [Fact]
        public void APolylineWithoutItsEnd_TheReportNamesNoLineOfADxf()
        {
            byte[] file = Small();
            string dxf = Saved(DwgReader.Open(new MemoryStream(file)));
            Break(file, HandleOf(dxf, "SEQEND", null));

            Recover(file, out DxfRepairReport report);

            Assert.Contains("SEQEND", Said(report));
            Assert.All(report.Repairs, one => Assert.Equal(0, one.Line));
            Assert.DoesNotContain(report.Repairs, one => one.Message.Contains(" on line "));
        }

        [Fact]
        public void ADamagedDrawingWithHistoriesOfSolids_SaysNothingOfThem()
        {
            byte[] file;

            using (
                Stream packed = typeof(DwgReaderRecoverTests).Assembly.GetManifestResourceStream(
                    "GeometryHelper.UnitTest.Dwg.Data.extrusions_AC1024.dwg.gz"
                )
            )
            using (var unpacked = new MemoryStream())
            {
                new GZipStream(packed, CompressionMode.Decompress).CopyTo(unpacked);
                file = unpacked.ToArray();
            }

            // The file header is read from its copy: the file is recovered, and nothing of the drawing is lost.
            Zero(file, 0x80, 0x6C);
            Recover(file, out DxfRepairReport report);

            Assert.Contains("copy", Said(report));
            Assert.DoesNotContain("dynamic or constraint data", Said(report));
        }

        private static void Zero(byte[] file, long at, int count)
        {
            for (long i = at; i < Math.Min(file.LongLength, at + count); i++)
            {
                file[i] = 0;
            }
        }

        private static long Find(byte[] file, uint word, long from = 0x100)
        {
            for (long at = from; at <= file.LongLength - 4; at++)
            {
                if (BitConverter.ToUInt32(file, (int)at) == word)
                {
                    return at;
                }
            }

            throw new InvalidOperationException("The file has no such page.");
        }

        private const uint PageMapType = 0x41630E3B;
        private const uint SectionMapType = 0x4163003B;

        [Theory]
        [MemberData(nameof(Versions))]
        public void ASoundFile_IsOpenedAsOpenDoesIt_WithAnEmptyReport(string version)
        {
            byte[] file = Drawing(version);

            DxfDatabase recovered = Recover(file, out DxfRepairReport report);

            Assert.True(report.Count == 0, Said(report));
            var expected = new MemoryStream();
            var actual = new MemoryStream();
            DwgReader.Open(new MemoryStream(file)).Save(expected);
            recovered.Save(actual);
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }

        [Theory]
        [InlineData("curves")]
        [InlineData("curves_AC1018")]
        [InlineData("curves_AC1021")]
        [InlineData("curves_AC1024")]
        [InlineData("curves_AC1027")]
        [InlineData("curves_AC1032")]
        [InlineData("blocks")]
        [InlineData("leaders_AC1032")]
        [InlineData("hatch_AC1032")]
        [InlineData("solids_AC1032")]
        public void ADrawingOfAutoCad_GivesAnEmptyReport(string name)
        {
            Recover(DwgAnswerKey.Dwg(name), out DxfRepairReport report);

            Assert.True(report.Count == 0, Said(report));
        }

        [Fact]
        public void AWrongCheckSumInTheFileHeaderOfR2000_IsReadPast()
        {
            byte[] file = Drawing("AC1015");
            file[0x4F] ^= 0xFF;

            Assert.Throws<FormatException>(() => DwgReader.Open(new MemoryStream(file)));
            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.True(report.CountOf(DxfRepairKind.DamagedMap) > 0, Said(report));
        }

        [Fact]
        public void TheLocatorsOfR2000Lost_TheSectionsAreFoundInTheFile()
        {
            byte[] file = Drawing("AC1015");
            Zero(file, 0x15, 4 + (6 * 9) + 2);

            Assert.Throws<FormatException>(() => DwgReader.Open(new MemoryStream(file)));
            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.Contains("it was found by its check sums", Said(report));
            Assert.DoesNotContain("more may be missing", Said(report));
        }

        [Fact]
        public void TheLocatorsOfR2000Lost_TheSecondHeaderPlacesTheObjectMap()
        {
            byte[] file = Drawing("AC1015");

            // The library writes no second header: one is put after the file, as AutoCAD writes one near the end of its own.
            var records = new List<byte>
            {
                0xD4,
                0x7B,
                0x21,
                0xCE,
                0x28,
                0x93,
                0x9F,
                0xBF,
                0x53,
                0x24,
                0x40,
                0x09,
                0x12,
                0x3C,
                0xAA,
                0x01,
            };
            var bits = new List<bool>();
            void Put(uint value, int count)
            {
                for (int i = count - 1; i >= 0; i--)
                {
                    bits.Add(((value >> i) & 1) != 0);
                }
            }

            // A bit long of two bits 00 and four bytes, the lowest first.
            void PutLong(int at)
            {
                Put(0, 2);

                for (int i = 0; i < 4; i++)
                {
                    Put(file[at + i], 8);
                }
            }

            for (int i = 0; i < 3; i++)
            {
                Put((uint)i, 8);
                PutLong(0x19 + (9 * i) + 1);
                PutLong(0x19 + (9 * i) + 5);
            }

            while (bits.Count % 8 != 0 || bits.Count < 400)
            {
                bits.Add(false);
            }

            for (int at = 0; at < bits.Count; at += 8)
            {
                records.Add((byte)Enumerable.Range(0, 8).Sum(i => bits[at + i] ? 0x80 >> i : 0));
            }

            Zero(file, 0x15, 4 + (6 * 9) + 2);

            DxfDatabase database = Recover(file.Concat(records).ToArray(), out DxfRepairReport report);

            HasEverything(database);
            Assert.Contains("second header", Said(report));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void APageTwiceInTheFile_TheWholeOneIsTaken(string version)
        {
            byte[] file = Drawing(version);

            // A data page says where it was written, masked by that place: the largest is copied to the end of the file, and
            // the one in its place broken.
            uint Head(long at, int word) => BitConverter.ToUInt32(file, (int)at + (4 * word)) ^ 0x4164536Bu ^ (uint)at;
            long page = Enumerable
                .Range(8, (file.Length - 32) / 32 - 8)
                .Select(i => 32L * i)
                .Where(at => Head(at, 0) == 0x4163043Bu)
                .OrderByDescending(at => Head(at, 2))
                .ThenBy(at => at)
                .First();
            byte[] copy = file.Skip((int)page).Take(32 + (int)Head(page, 2)).ToArray();
            file[page + 32 + (Head(page, 2) / 2)] ^= 0x5A;

            DxfDatabase database = Recover(file.Concat(copy).ToArray(), out DxfRepairReport report);

            HasEverything(database);
            Assert.DoesNotContain(report.Repairs, one => one.Kind == DxfRepairKind.LostData);
            Assert.Equal(0, report.CountOf(DxfRepairKind.WrongCheckSum));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheFileHeaderLost_ItsCopyIsRead(string version)
        {
            byte[] file = Drawing(version);
            Zero(file, 0x80, 0x6C);

            Assert.Throws<FormatException>(() => DwgReader.Open(new MemoryStream(file)));
            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.Contains("copy", Said(report));
        }

        [Theory]
        [InlineData("AC1018", PageMapType)]
        [InlineData("AC1018", SectionMapType)]
        [InlineData("AC1024", PageMapType)]
        [InlineData("AC1027", SectionMapType)]
        [InlineData("AC1032", PageMapType)]
        [InlineData("AC1032", SectionMapType)]
        public void AMapOfThePagesLost_ThePagesAreFoundByWalkingOverTheFile(string version, uint map)
        {
            byte[] file = Drawing(version);
            Zero(file, Find(file, map), 40);

            Assert.Throws<FormatException>(() => DwgReader.Open(new MemoryStream(file)));
            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.True(report.CountOf(DxfRepairKind.DamagedMap) > 0, Said(report));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1032")]
        public void TheHeaderAndBothMapsLost_EverySectionIsKnownByWhatItHolds(string version)
        {
            byte[] file = Drawing(version);
            Zero(file, Find(file, PageMapType), 40);
            Zero(file, Find(file, SectionMapType), 40);
            Zero(file, 0x80, 0x6C);
            Zero(file, file.Length - 0x6C, 0x6C);

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.True(report.Count > 0);
        }

        [Theory]
        [InlineData(0x80, 0x400)]
        [InlineData(0x480, 0x400)]
        public void TheFileHeaderOrTheFirstPageMapOfR2007Lost_TheOtherCopyIsRead(int at, int count)
        {
            byte[] file = Drawing("AC1021");
            Zero(file, at, count);

            Assert.Throws<FormatException>(() => DwgReader.Open(new MemoryStream(file)));
            DxfDatabase database = Recover(file, out DxfRepairReport report);

            HasEverything(database);
            Assert.True(report.CountOf(DxfRepairKind.DamagedMap) > 0, Said(report));
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void BytesPutIntoTheFile_LeaveWhatTheyDidNotStandIn(string version)
        {
            byte[] sound = Drawing(version);
            int at = sound.Length / 2;
            byte[] file = sound.Take(at).Concat(new byte[16]).Concat(sound.Skip(at)).ToArray();

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            // At most what stood in the one page or object the bytes were put into is gone, and every loss is told.
            int kept = database.ModelSpace.OfType<DxfLine>().Count();
            Assert.True(kept > 0, Said(report));
            Assert.True(kept == Lines || report.CountOf(DxfRepairKind.LostData) > 0, Said(report));
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void AFileCutShort_GivesWhatIsBeforeTheCut_AndSaysSo(string version)
        {
            byte[] sound = Drawing(version);
            byte[] file = sound.Take((int)(sound.LongLength * 99 / 100)).ToArray();

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.True(database.ModelSpace.Count() > 0);
            Assert.True(report.CountOf(DxfRepairKind.Truncated) > 0, Said(report));
        }

        [Fact]
        public void ABrokenObject_IsLeftOutByItsHandleAndKind_AndTheRestStays()
        {
            byte[] file = Drawing("AC1015");
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            string handle = sound.ModelSpace.OfType<DxfLine>().Skip(100).First().Handle;
            ulong number = Convert.ToUInt64(handle, 16);
            long at = DwgContainer.Read(file).ObjectMap.Single(p => p.Key == number).Value;
            file[at + 8] ^= 0xFF;

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Equal(Lines - 1, database.ModelSpace.OfType<DxfLine>().Count());
            DxfRepair repair = Assert.Single(report.Repairs, r => r.Kind == DxfRepairKind.LostData);
            Assert.Equal(handle, repair.Handle);
            Assert.Equal("LINE", repair.ObjectType);
            Assert.Equal(DxfRepairAction.Erased, repair.Action);
        }

        [Theory]
        [InlineData("BLOCK_RECORD", "*Model_Space")]
        [InlineData("LAYER", "0")]
        public void WhatTheDrawingCannotDoWithout_IsMadeAnew(string kind, string name)
        {
            byte[] file = Drawing("AC1015");
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            string handle = kind == "LAYER" ? sound.LayerTable["0"].Handle : sound.ModelSpace.Handle;
            ulong number = Convert.ToUInt64(handle, 16);
            long at = DwgContainer.Read(file).ObjectMap.Single(p => p.Key == number).Value;
            file[at + 6] ^= 0xFF;

            DxfDatabase database = Recover(file, out DxfRepairReport report);

            Assert.Equal(Lines, database.ModelSpace.OfType<DxfLine>().Count());
            Assert.True(report.CountOf(DxfRepairKind.Rebuilt) > 0, name + Environment.NewLine + Said(report));
            Assert.True(database.LayerTable.Has("0"));
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void WhatIsRecovered_IsWrittenAndReadAgain(string version)
        {
            byte[] file = Drawing(version);
            Zero(file, version == "AC1015" ? 0x15 : 0x80, version == "AC1015" ? 60 : 0x6C);
            DxfDatabase database = Recover(file, out _);

            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(database, "AC1032")));

            HasEverything(again);
        }

        [Fact]
        public void BytesThatAreNotADwg_AndAVersionNotRead_AreRefused()
        {
            Assert.Throws<FormatException>(() => Recover(new byte[4096], out _));
            Assert.Throws<FormatException>(() => Recover(Encoding.ASCII.GetBytes("AC1032"), out _));
            byte[] old = Drawing("AC1015");
            Encoding.ASCII.GetBytes("AC1014").CopyTo(old, 0);
            Assert.Throws<NotSupportedException>(() => Recover(old, out _));
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public async Task RandomDamage_IsRecoveredOrRefused_AndNeverRunsOn(string version)
        {
            byte[] sound = Drawing(version);
            var random = new Random(18);

            for (int i = 0; i < 40; i++)
            {
                byte[] file = DwgDamage.Random(sound, random);
                Task work = Task.Run(() =>
                {
                    try
                    {
                        Recover(file, out _);
                    }
                    catch (FormatException) { }
                    catch (NotSupportedException) { }
                });

                Task first = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(60)));
                Assert.True(first == work, "The recovery " + i + " did not end.");
                await work;
            }
        }

        [Fact]
        public void AStop_IsObeyed()
        {
            byte[] file = Drawing("AC1032");
            Zero(file, 0x80, 0x6C);
            var stop = new CancellationTokenSource();
            stop.Cancel();

            Assert.ThrowsAny<OperationCanceledException>(() =>
                DwgReader.Recover(file, "a stream", null, stop.Token, out _)
            );
        }
    }

    /// <summary>One random damage of a file: bytes overwritten, put in, taken out, or the end cut off.</summary>
    internal static class DwgDamage
    {
        public static byte[] Random(byte[] sound, Random random)
        {
            int at = random.Next(6, sound.Length);
            int size = new[] { 1, 16, 512 }[random.Next(3)];

            switch (random.Next(5))
            {
                case 0:
                    return sound.Take(at).ToArray();
                case 1:
                    var extra = new byte[size];
                    random.NextBytes(extra);
                    return sound.Take(at).Concat(extra).Concat(sound.Skip(at)).ToArray();
                case 2:
                    return sound.Take(at).Concat(sound.Skip(at + size)).ToArray();
                default:
                    var file = (byte[])sound.Clone();
                    bool zero = random.Next(2) == 0;

                    for (int i = at; i < Math.Min(file.Length, at + size); i++)
                    {
                        file[i] = zero ? (byte)0 : (byte)random.Next(256);
                    }

                    return file;
            }
        }
    }
}
