using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The character maps and faces of a TrueType font (<see cref="DxfTrueTypeFont.Read(byte[])"/>): the subtable of symbols of
    /// the TCVN fonts of Vietnamese drawings (.VnTimeH, .VnArialH), whose codes stand at themselves and not at U+F000 on, and a
    /// face of a collection by its index; read from fonts the tests write.
    /// </summary>
    public class DxfTrueTypeFontMapTests
    {
        private static readonly Tolerance Close = new Tolerance(1E-9, 1E-9);

        /// <summary>The tests' letters mapped as .VnTimeH maps them: a subtable of symbols of the codes themselves.</summary>
        private static byte[] Tcvn() => TrueTypeFile.Font(TrueTypeFile.Letters(), "GH Tcvn", 0, true);

        [Fact]
        public void ASymbolMapOfTheCodesThemselves_IsAFontOfLetters()
        {
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(Tcvn());

            Assert.NotNull(font);
            Assert.False(font.IsSymbols);
            Assert.Equal(700.0, font.Above);
            Assert.Equal(600.0, font.GlyphOf('A').Advance);
            Assert.Equal(800.0, font.GlyphOf(0xD8).Advance);
            Assert.Null(font.GlyphOf(0xF041));
            Assert.Null(font.GlyphOf(0x1EA1));
        }

        [Fact]
        public void ATextOfASymbolMapOfTheCodesThemselves_IsMeasuredByItsLetters()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-truetype-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "gh-tcvn.ttf"), Tcvn());
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var style = new DxfTextStyleTableRecord { Name = "GH", FileName = "gh-tcvn.ttf" };
                db.TextStyleTable.Add(style);
                style.Font = new DxfFontDescriptor("GH Tcvn", false, false, 0, 2);
                var text = new DxfDBText
                {
                    TextString = "HA",
                    Height = 7,
                    TextStyleName = "GH",
                    Position = new GeoPoint3(0, 0, 0),
                };
                db.ModelSpace.AppendEntity(text);

                // 7 high is 0.01 to the unit: from the pen, H advancing 7 and inked 7.2 up, then A inked to 6.1 past its pen.
                GeoAabb3 box = text.GeometricExtents;
                Assert.True(new GeoPoint3(0, 0, 0).IsEqualTo(box.Min, Close), box.Min.ToString());
                Assert.True(new GeoPoint3(13.1, 7.2, 0).IsEqualTo(box.Max, Close), box.Max.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void AFaceOfACollection_IsReadByItsIndex()
        {
            byte[] collection = TrueTypeFile.Collection(TrueTypeFile.Letters());

            DxfTrueTypeFont first = DxfTrueTypeFont.Read(collection, 0);
            DxfTrueTypeFont second = DxfTrueTypeFont.Read(collection, 1);

            Assert.Equal("GH Test", first.TypeFace);
            Assert.Equal("GH Other", second.TypeFace);
            Assert.True(second.IsCollection);
            Assert.True(second.IsFace("gh other", false, false));
            Assert.Equal(600.0, second.GlyphOf('A').Advance);
            Assert.Equal("GH Test", DxfTrueTypeFont.Read(collection).TypeFace);
        }

        [Fact]
        public void AFaceTheFileHasNot_IsNoFont()
        {
            byte[] collection = TrueTypeFile.Collection(TrueTypeFile.Letters());

            Assert.Null(DxfTrueTypeFont.Read(collection, 2));
            Assert.Null(DxfTrueTypeFont.Read(collection, -1));
            Assert.Null(DxfTrueTypeFont.Read(collection, int.MaxValue));
            Assert.Null(DxfTrueTypeFont.Read(TrueTypeFile.Font(TrueTypeFile.Letters()), 1));
            Assert.Null(DxfTrueTypeFont.Read(null, 0));
        }

        [Fact]
        public void TheseFontsCutShort_OrOfABytePutWrong_AreReadOrRefused_AndNeverThrow()
        {
            var random = new Random(20261222);

            foreach (byte[] whole in new[] { Tcvn(), TrueTypeFile.Collection(TrueTypeFile.Letters()) })
            {
                for (int length = 0; length <= whole.Length; length++)
                {
                    Measured(whole.Take(length).ToArray());
                }

                for (int round = 0; round < 3000; round++)
                {
                    byte[] wrong = (byte[])whole.Clone();

                    for (int k = random.Next(1, 4); k > 0; k--)
                    {
                        wrong[random.Next(wrong.Length)] = (byte)random.Next(256);
                    }

                    Measured(wrong);
                }
            }

            void Measured(byte[] bytes)
            {
                foreach (int face in new[] { 0, 1, 70000 })
                {
                    DxfTrueTypeFont read = DxfTrueTypeFont.Read(bytes, face);

                    foreach (int number in new[] { 'A', 'H', 0xD8, 0x4E2D, 0xF041 })
                    {
                        read?.GlyphOf(number);
                    }
                }
            }
        }

        /// <summary>The tests' letters and those given, mapped by a subtable of Windows' Unicode or of symbols.</summary>
        private static byte[] With(bool symbols, params TrueTypeFile.Letter[] more) =>
            TrueTypeFile.Font(TrueTypeFile.Letters().Concat(more).ToList(), "GH Test", 0, symbols);

        [Fact]
        public void TheMiddleDotAFontHasNot_IsItsBulletOperator()
        {
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(
                With(false, new TrueTypeFile.Letter(0x2219, 333, 50, 300, 250, 500))
            );

            Assert.Equal(333.0, font.GlyphOf(0xB7).Advance);
            Assert.Equal(333.0, font.GlyphOf(0x2219).Advance);
            Assert.Null(DxfTrueTypeFont.Read(With(false)).GlyphOf(0xB7));
        }

        [Fact]
        public void TheMiddleDotAFontHas_IsItsOwn()
        {
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(
                With(
                    false,
                    new TrueTypeFile.Letter(0xB7, 222, 50, 300, 150, 400),
                    new TrueTypeFile.Letter(0x2219, 333, 50, 300, 250, 500)
                )
            );

            Assert.Equal(222.0, font.GlyphOf(0xB7).Advance);
        }

        [Fact]
        public void ASymbolMapWithAnAAtBothPlaces_IsStillAFontOfSymbols()
        {
            var letters = TrueTypeFile.Letters().ToList();
            letters.Add(new TrueTypeFile.Letter(0xF041, 900, 0, 0, 800, 700));
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(TrueTypeFile.Font(letters, "GH Test", 0, true));

            Assert.True(font.IsSymbols);
            Assert.Equal(900.0, font.GlyphOf('A').Advance);
        }

        /// <summary>A font whose name table, put at the end of the file, has many records of the family over the same bytes.</summary>
        private static byte[] ManyNames(int records, int size)
        {
            List<byte> bytes = TrueTypeFile.Font(TrueTypeFile.Letters()).ToList();
            var name = new List<byte>();
            void U16(int value) => name.AddRange(new[] { (byte)(value >> 8), (byte)value });
            U16(0);
            U16(records);
            U16(6 + (12 * records));

            for (int i = 0; i < records; i++)
            {
                foreach (int value in new[] { 3, 1, 0x409, 1, size, 0 })
                {
                    U16(value);
                }
            }

            name.AddRange(new byte[size]);
            int tables = (bytes[4] << 8) | bytes[5];

            for (int record = 12; record < 12 + (16 * tables); record += 16)
            {
                if (bytes[record] == 'n' && bytes[record + 1] == 'a')
                {
                    for (int k = 0; k < 4; k++)
                    {
                        bytes[record + 8 + k] = (byte)(bytes.Count >> (24 - (8 * k)));
                        bytes[record + 12 + k] = (byte)(name.Count >> (24 - (8 * k)));
                    }
                }
            }

            bytes.AddRange(name);
            return bytes.ToArray();
        }

        [Fact]
        public void ANameTableThatNamesTheSameBytesOverAndOver_GivesNoMoreThan65536Letters()
        {
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(ManyNames(2000, 60000));

            var families = (string[])
                typeof(DxfTrueTypeFont)
                    .GetField("_families", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(font);
            Assert.InRange(families.Sum(family => family.Length), 30000, 65536);
        }

        /// <summary>A test of an installed font, skipped, and said so, on a machine that has not got its file.</summary>
        private sealed class InstalledFontFactAttribute : FactAttribute
        {
            public InstalledFontFactAttribute(string file)
            {
                if (PathOf(file) == null)
                {
                    Skip = "The font " + file + " is not installed.";
                }
            }
        }

        private static string PathOf(string file) =>
            new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft",
                    "Windows",
                    "Fonts"
                ),
            }
                .Select(folder => Path.Combine(folder, file))
                .FirstOrDefault(File.Exists);

        private static void IsAsAutoCad(string file)
        {
            DxfTrueTypeFont font = DxfTrueTypeFont.Read(File.ReadAllBytes(PathOf(file)));
            Assert.NotNull(font);
            Assert.False(font.IsSymbols);

            // AutoCAD 2021, textbox of "HcH" less that of "HH", 1 000 high (accoreconsole, ghft1): the advance of c.
            foreach (KeyValuePair<int, double> pair in Advances[file])
            {
                Assert.Equal(pair.Value, font.GlyphOf(pair.Key).Advance * 1000.0 / font.Above, 3);
            }
        }

        private static readonly Dictionary<string, Dictionary<int, double>> Advances = new Dictionary<
            string,
            Dictionary<int, double>
        >
        {
            {
                "VHTIME.TTF",
                new Dictionary<int, double>
                {
                    { 0x41, 1066.3302 },
                    { 0x61, 1066.3302 },
                    { 0x57, 1393.6554 },
                    { 0x20, 369.1421 },
                    { 0x35, 738.2841 },
                    { 0xB5, 1066.3302 },
                    { 0xB7, 1066.3302 },
                    { 0xC8, 1066.3302 },
                    { 0xE1, 1066.3302 },
                    { 0xF5, 922.8551 },
                    { 0x2018, 491.7088 },
                    { 0x2013, 1476.5682 },
                }
            },
            {
                "VHARIAL.TTF",
                new Dictionary<int, double>
                {
                    { 0x41, 931.7872 },
                    { 0x61, 931.7872 },
                    { 0x57, 1318.5539 },
                    { 0x20, 388.1310 },
                    { 0x35, 776.9441 },
                    { 0xA9, 931.7872 },
                    { 0xB7, 931.7872 },
                    { 0xC8, 931.7872 },
                    { 0xE1, 1086.6303 },
                    { 0xF5, 1008.8677 },
                    { 0x2018, 310.3683 },
                    { 0x2013, 776.9441 },
                }
            },
        };

        [InstalledFontFact("VHTIME.TTF")]
        public void VnTimeH_HasTheAdvancesAutoCadDrawsItsCodesBy() => IsAsAutoCad("VHTIME.TTF");

        [InstalledFontFact("VHARIAL.TTF")]
        public void VnArialH_HasTheAdvancesAutoCadDrawsItsCodesBy() => IsAsAutoCad("VHARIAL.TTF");
    }
}
