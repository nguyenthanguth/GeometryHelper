using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Entity plot style flags (ByLayer 0, ByBlock 1, ByDictionaryDefault 2, ByObjectId 3) and the plot style handle (group 390)
    /// written to and read from a DWG across every version <see cref="DwgWriter"/> writes: R2000 through R2018.
    /// AutoCAD 2021 writes neither 380 nor 390 for ByLayer (0), group 380 = 1 for ByBlock, group 380 = 2 for
    /// ByDictionaryDefault, and group 390 alone (no 380) for ByObjectId (3), and omits both for a SEQEND whose DWG handle is 0.
    /// </summary>
    public class DwgPlotStyleTests
    {
        private const string StyleOneHandle = "F001";
        private const string NormalHandle = "F";

        private static string G(int code, string value) => code.ToString().PadLeft(3) + "\n" + value + "\n";

        private static string Line(string handle, double y, string plotStyleGroups) =>
            G(0, "LINE")
            + G(5, handle)
            + G(330, "70")
            + G(100, "AcDbEntity")
            + G(8, "0")
            + plotStyleGroups
            + G(100, "AcDbLine")
            + G(10, "0.0")
            + G(20, y.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
            + G(30, "0.0")
            + G(11, "10.0")
            + G(21, y.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
            + G(31, "0.0");

        /// <summary>
        /// An STB drawing (PSTYLEMODE 0) based on <c>curves_AC1032</c> with a second named plot style (<c>Style_1</c>, handle
        /// <c>F001</c>) and seven lines covering every plot style flag and edge case.
        /// </summary>
        private static string StbDrawing()
        {
            string text = DxfDatabase
                .Open(new MemoryStream(DwgAnswerKey.Key("curves_AC1032"), false))
                .ToText()
                .Replace("\r\n", "\n");

            text = text.Replace("$PSTYLEMODE\n290\n     1\n", "$PSTYLEMODE\n290\n     0\n");
            text = text.Replace("$PSTYLEMODE\n290\n1\n", "$PSTYLEMODE\n290\n0\n");

            // Raise HANDSEED above the handles added below.
            int seedAt = text.IndexOf("$HANDSEED\n", StringComparison.Ordinal);
            int seedValStart = text.IndexOf('\n', text.IndexOf('\n', seedAt) + 1) + 1;
            int seedValEnd = text.IndexOf('\n', seedValStart);
            text = text.Substring(0, seedValStart) + "F100" + text.Substring(seedValEnd);

            // Add Style_1 (F001) to ACAD_PLOTSTYLENAME (handle E) and its ACDBPLACEHOLDER object.
            int dictEntry = text.IndexOf("Normal\n350\nF\n", StringComparison.Ordinal);
            Assert.True(dictEntry >= 0, "Normal plot style entry not found");
            text = text.Insert(dictEntry + "Normal\n350\nF\n".Length, G(3, "Style_1") + G(350, StyleOneHandle));

            int objectsAt = text.IndexOf("\nOBJECTS\n", StringComparison.Ordinal);
            int objectsEnd = text.IndexOf("  0\nENDSEC\n", objectsAt, StringComparison.Ordinal);
            string placeholder =
                G(0, "ACDBPLACEHOLDER")
                + G(5, StyleOneHandle)
                + G(102, "{ACAD_REACTORS")
                + G(330, "E")
                + G(102, "}")
                + G(330, "E");
            text = text.Insert(objectsEnd, placeholder);

            int entitiesAt = text.IndexOf("\nENTITIES\n", StringComparison.Ordinal);
            int entitiesEnd = text.IndexOf("  0\nENDSEC\n", entitiesAt, StringComparison.Ordinal);
            string lines =
                Line("F010", 0, string.Empty)
                + Line("F011", 10, G(380, "1"))
                + Line("F012", 20, G(380, "2"))
                + Line("F013", 30, G(380, "3") + G(390, StyleOneHandle))
                + Line("F014", 40, G(390, NormalHandle))
                + Line("F015", 50, G(380, "0"))
                + Line("F016", 60, G(380, "3"))
                + Line("F017", 70, G(380, "3") + G(390, "DEAD"));
            return text.Insert(entitiesEnd, lines);
        }

        private static DwgRecord RecordOf(byte[] dwg, ulong handle)
        {
            string dxf = Encoding.UTF8.GetString(DwgReader.ToDxf(dwg));
            DwgDrawing drawing = DwgDrawing.Parse(dxf);
            return drawing.Find(handle);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void EntityPlotStyleFlagsAndHandle_RoundTripThroughDwg_InEverySupportedVersion(string version)
        {
            DxfDatabase source = DxfDatabase.Parse(StbDrawing());
            byte[] dwg;

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(source, stream, version);
                dwg = stream.ToArray();
            }

            Assert.Equal(version, DwgContainer.VersionOf(dwg));

            DwgGroups byLayer = RecordOf(dwg, 0xF010).Of("AcDbEntity");
            Assert.False(byLayer.Has(380));
            Assert.False(byLayer.Has(390));

            DwgGroups byBlock = RecordOf(dwg, 0xF011).Of("AcDbEntity");
            Assert.Equal(1, byBlock.Int(380, -1));
            Assert.False(byBlock.Has(390));

            DwgGroups byDefault = RecordOf(dwg, 0xF012).Of("AcDbEntity");
            Assert.Equal(2, byDefault.Int(380, -1));
            Assert.False(byDefault.Has(390));

            DwgGroups byObjectIdWith380 = RecordOf(dwg, 0xF013).Of("AcDbEntity");
            Assert.False(byObjectIdWith380.Has(380));
            Assert.Equal(0xF001UL, byObjectIdWith380.Handle(390));

            DwgGroups byObjectId390Only = RecordOf(dwg, 0xF014).Of("AcDbEntity");
            Assert.False(byObjectId390Only.Has(380));
            Assert.Equal(0xFUL, byObjectId390Only.Handle(390));

            DwgGroups explicitByLayer = RecordOf(dwg, 0xF015).Of("AcDbEntity");
            Assert.False(explicitByLayer.Has(380));
            Assert.False(explicitByLayer.Has(390));

            DwgGroups missingHandle = RecordOf(dwg, 0xF016).Of("AcDbEntity");
            Assert.False(missingHandle.Has(380));
            Assert.False(missingHandle.Has(390));

            DwgGroups danglingHandle = RecordOf(dwg, 0xF017).Of("AcDbEntity");
            Assert.False(danglingHandle.Has(380));
            Assert.False(danglingHandle.Has(390));
        }

        [Fact]
        public void ASeqEndWithNullPlotStyleHandle_EmitsNeither380Nor390_AfterDwgRoundTrip()
        {
            DxfDatabase source = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("blocks_AC1032"), false));
            byte[] dwg;

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(source, stream, "AC1032");
                dwg = stream.ToArray();
            }

            DwgDrawing back = DwgDrawing.Parse(Encoding.UTF8.GetString(DwgReader.ToDxf(dwg)));
            List<DwgRecord> seqEnds = back.All.Where(r => r.Type == "SEQEND").ToList();
            Assert.NotEmpty(seqEnds);

            foreach (DwgRecord seqEnd in seqEnds)
            {
                DwgGroups common = seqEnd.Of("AcDbEntity");
                Assert.False(common.Has(380));
                Assert.False(common.Has(390));
            }
        }

        [Fact]
        public void EntityPlotStyleGroup_FollowsLineWeightInAcDbEntity_AsAutoCadWritesDxf()
        {
            string text = StbDrawing();
            int at = text.IndexOf("F011\n", StringComparison.Ordinal);
            int lineAt = text.IndexOf("100\nAcDbLine\n", at, StringComparison.Ordinal);
            text = text.Insert(lineAt, G(370, "50"));

            byte[] dwg;

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(DxfDatabase.Parse(text), stream, "AC1032");
                dwg = stream.ToArray();
            }

            DwgRecord line = RecordOf(dwg, 0xF011);
            List<int> codes = line.Body.Select(g => g.Key).ToList();
            int weightIndex = codes.IndexOf(370);
            int plotStyleIndex = codes.IndexOf(380);
            Assert.True(weightIndex >= 0, "Expected group 370");
            Assert.True(plotStyleIndex > weightIndex, "Expected group 380 after group 370");
        }

        [Theory]
        [InlineData(0xF010UL, 0)]
        [InlineData(0xF011UL, 2)]
        [InlineData(0xF012UL, 1)]
        [InlineData(0xF013UL, 3)]
        public void DwgBinaryPlotStyleFlags_MatchAutoCad2021BitEncoding(ulong handle, int expectedDwgFlags)
        {
            DwgDrawing drawing = DwgDrawing.Parse(StbDrawing());
            List<string> classes = drawing.Classes.Select(k => k.Of(null).Text(1).Trim()).ToList();
            var written = new HashSet<ulong>(
                drawing.All.Where(r => !DwgObjectWriter.IsOfDxfAlone(r)).Select(r => r.Handle)
            );
            var writer = new DwgObjectWriter(drawing, 1032, classes, written);
            byte[] encoded = writer.Write(drawing.Find(handle));

            // Skip modular-short object size, modular-char handle-stream size, and common entity fields before plotstyle flags.
            var bits = new DwgBitReader(encoded, 0, encoded.LongLength * 8);
            bits.ModularShort();
            bits.ModularChar(false);
            bits.ObjectType();
            bits.Handle();
            Assert.Equal(0, bits.BitShort()); // EED
            Assert.False(bits.Bit()); // proxy graphics
            bits.Bits2(); // entity mode
            bits.BitLong(); // reactors
            bits.Bit(); // no xdictionary
            bits.Bit(); // data store (R2013+)
            bits.BitShort(); // ENC colour (ByLayer)
            bits.BitDouble(); // linetype scale
            bits.Bits2(); // linetype flags
            bits.Bits2(); // material flags (R2007+)
            bits.RawChar(); // shadow flags (R2007+)
            int actualDwgFlags = bits.Bits2();

            Assert.Equal(expectedDwgFlags, actualDwgFlags);
        }
    }
}
